using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class EventEvidencePersistenceTests
{
    private static readonly DateTimeOffset First = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Text = "The committee announced a rate decision. Inflation expectations remain uncertain.";
    private const string Excerpt = "The committee announced a rate decision.";
    private SqliteTestDatabase _database = null!;
    private SqliteEventEvidenceStore _store = null!;
    private EvidenceTestClock _clock = null!;

    [SetUp]
    public async Task SetUpAsync()
    {
        _database = SqliteTestDatabase.Create(nameof(EventEvidencePersistenceTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(_database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        await HistoricalDocumentIntegritySchema.InitializeAsync(_database.ConnectionString, CancellationToken.None);
        var archive = new ResearchArchive(_database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        await archive.SaveAsync(new("article", "https://example.org/article", Text, "Publisher", First, First, First, "archive-capture"), CancellationToken.None);
        await archive.SaveAsync(new("metadata", "https://example.org/metadata", Text, "GDELT", First, First, First, "provider-timestamp", Kind: "gdelt-metadata"), CancellationToken.None);
        await archive.SaveAsync(new("future", "https://example.org/future", Text, "Publisher", First, First.AddDays(5), First.AddDays(5), "archive-capture"), CancellationToken.None);
        _clock = new(First.AddDays(3));
        _store = new(_database.ConnectionString, _clock);
        await _store.InitializeAsync(CancellationToken.None);
    }

    [TearDown]
    public async Task TearDownAsync() => await _database.DisposeAsync();

    [Test]
    public async Task SaveAsync_ReplayAfterSourceChange_KeepsFrozenEvidenceAndOriginalRecordingTime()
    {
        var request = Request();
        var saved = await _store.SaveAsync(request, CancellationToken.None);
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "UPDATE document_snapshots SET text='Corrected future statement' WHERE id='article';";
        await command.ExecuteNonQueryAsync();
        _clock.Now = First.AddDays(10);

        var replay = await _store.SaveAsync(request, CancellationToken.None);
        var restarted = new SqliteEventEvidenceStore(_database.ConnectionString, _clock);
        await restarted.InitializeAsync(CancellationToken.None);
        var loaded = await restarted.GetAsync(request.Id, CancellationToken.None);

        Assert.That(replay.RecordedAt, Is.EqualTo(saved.RecordedAt));
        Assert.That(loaded!.Evidence[0].Excerpt, Is.EqualTo(Excerpt));
        Assert.That(loaded.Evidence[0].ContentHash, Is.EqualTo(ContentFingerprint.ComputeSha256Hex(Text)));
        Assert.That(loaded.RecordedAt, Is.EqualTo(First.AddDays(3)));
        Assert.That(await restarted.GetAsync("missing", CancellationToken.None), Is.Null);
        Assert.ThrowsAsync<InvalidOperationException>(() => _store.SaveAsync(request with { Reviewer = "other" }, CancellationToken.None));
    }

    [TestCase("hash")]
    [TestCase("excerpt")]
    [TestCase("future")]
    [TestCase("metadata")]
    [TestCase("tampered")]
    [TestCase("missing")]
    [TestCase("future-review")]
    public async Task SaveAsync_UnprovenOrUnavailableEvidence_RejectsValidation(string defect)
    {
        var request = Request();
        if (defect == "tampered")
        {
            await using var db = await _database.OpenConnectionAsync();
            await using var command = db.CreateCommand();
            command.CommandText = "UPDATE document_snapshots SET text='Changed statement' WHERE id='article';";
            await command.ExecuteNonQueryAsync();
            request = request with { Evidence = [new("article", ContentFingerprint.ComputeSha256Hex("Changed statement"), "Changed statement")] };
        }
        request = defect switch
        {
            "hash" => request with { Evidence = [request.Evidence[0] with { ExpectedContentHash = new('B', 64) }] },
            "excerpt" => request with { Evidence = [request.Evidence[0] with { Excerpt = "Not present in the source" }] },
            "tampered" => request,
            "future-review" => request with { ReviewedAt = _clock.Now.AddTicks(1) },
            _ => request with { Evidence = [request.Evidence[0] with { DocumentVersionId = defect }] }
        };

        Assert.ThrowsAsync<ArgumentException>(() => _store.SaveAsync(request, CancellationToken.None));

        Assert.That(await _store.GetAsync("validation", CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task SaveAsync_FailedEvidenceWriteAndCancellation_RollBackValidation()
    {
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER reject_event_evidence BEFORE INSERT ON event_validation_evidence BEGIN SELECT RAISE(ABORT,'Injected write failure'); END;";
        await command.ExecuteNonQueryAsync();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAsync<SqliteException>(() => _store.SaveAsync(Request(), CancellationToken.None));
        Assert.CatchAsync<OperationCanceledException>(() => _store.SaveAsync(Request(), cancellation.Token));

        Assert.That(await _store.GetAsync("validation", CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task GetAsync_RelationalMutationAndCorruptHash_RejectsInvalidEvidence()
    {
        await _store.SaveAsync(Request(), CancellationToken.None);
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "UPDATE event_validation_evidence SET excerpt='Changed';";

        Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync());
        command.CommandText = "DELETE FROM event_evidence_validations;";
        Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync());
        command.CommandText = "DROP TRIGGER immutable_event_validation_update; UPDATE event_evidence_validations SET content_hash='corrupt';";
        await command.ExecuteNonQueryAsync();

        Assert.ThrowsAsync<InvalidDataException>(() => _store.GetAsync("validation", CancellationToken.None));
    }

    [Test]
    public async Task SaveAsync_OriginalHistoricalVersion_DoesNotSubstituteCorrectedCurrentText()
    {
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO historical_documents(id,provider,source_url,published_at,first_available_at,discovered_at,text,publisher,extraction_status,retrieved_at)
            VALUES('fed','fed-rss','https://example.org/fed',$published,$published,$corrected,'Corrected future statement','Fed','complete',$corrected);
            INSERT INTO historical_document_versions(document_id,content_hash,captured_at,extractor_version,extraction_status,text)
            VALUES('fed',$hash,$captured,'fixture','complete',$text);
            INSERT INTO legacy_document_version_provenance(version_id,source_url,publisher,published_at,first_available_at,availability_basis,observed_at)
            SELECT id,'https://example.org/fed','Fed',$published,$captured,'fixture-capture',$captured
            FROM historical_document_versions WHERE document_id='fed';
            """;
        command.Parameters.AddWithValue("$published", First.ToString("O"));
        command.Parameters.AddWithValue("$captured", First.AddDays(1).ToString("O"));
        command.Parameters.AddWithValue("$corrected", First.AddDays(5).ToString("O"));
        command.Parameters.AddWithValue("$text", Text);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(Text));
        await command.ExecuteNonQueryAsync();
        command.CommandText = "SELECT id FROM historical_document_versions WHERE document_id='fed';";
        var version = Convert.ToInt64(await command.ExecuteScalarAsync());

        var saved = await _store.SaveAsync(Request() with { Evidence = [new("fed:version:" + version, ContentFingerprint.ComputeSha256Hex(Text), Excerpt)] }, CancellationToken.None);

        Assert.That(saved.Evidence[0].AvailableAt, Is.EqualTo(First.AddDays(1)));
        Assert.That(saved.Evidence[0].Excerpt, Is.EqualTo(Excerpt));
    }

    [Test]
    public async Task Controller_ValidMissingAndConflictingVersions_ReturnsExpectedResponses()
    {
        var controller = new EventEvidenceValidationsController(_store);

        Assert.That(await controller.SaveAsync(Request(), CancellationToken.None), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.GetAsync("validation", CancellationToken.None), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.GetAsync("missing", CancellationToken.None), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.SaveAsync(Request() with { Id = "new", Reviewer = " " }, CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        var conflict = (ObjectResult)await controller.SaveAsync(Request() with { Rationale = "Different" }, CancellationToken.None);
        Assert.That(conflict.StatusCode, Is.EqualTo(422));
    }

    private static EventValidationRequest Request() => new("validation", "event", "policy", true, First.AddDays(2), "reviewer",
        "manual-review", "Documented decision", [new("article", ContentFingerprint.ComputeSha256Hex(Text), Excerpt)]);
}
