using AlgoTrader.DocumentProcessing;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class ResearchDocumentTemporalIntegrityTests
{
    private const string JanuaryStart = "2025-01-01T00:00:00+00:00";
    private const string FirstCapture = "2025-01-10T00:00:00+00:00";
    private const string CorrectionCapture = "2025-02-10T00:00:00+00:00";
    private SqliteTestDatabase _database = null!;
    private ResearchArchive _archive = null!;

    [SetUp]
    public async Task SetUpAsync()
    {
        _database = SqliteTestDatabase.Create(nameof(ResearchDocumentTemporalIntegrityTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(_database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        await HistoricalDocumentIntegritySchema.InitializeAsync(_database.ConnectionString, CancellationToken.None);
        _archive = new ResearchArchive(_database.ConnectionString);
        await _archive.InitializeAsync(CancellationToken.None);
    }

    [TearDown]
    public async Task TearDownAsync() => await _database.DisposeAsync();

    [Test]
    public async Task ReadWindowAsync_CorrectionAfterCutoffReturnsOriginalVersion()
    {
        await SeedDocumentAsync(CorrectionCapture);
        await SeedVersionAsync(FirstCapture, "Original inflation statement", "complete");
        await SeedVersionAsync(CorrectionCapture, "Corrected future inflation statement", "complete");

        var result = await ReadAsync("2025-01-20T00:00:00+00:00");

        Assert.That(result.Documents, Has.Length.EqualTo(1));
        Assert.That(result.Documents[0].Text, Is.EqualTo("Original inflation statement"));
        Assert.That(result.Documents[0].FirstSeenAt, Is.EqualTo(DateTimeOffset.Parse(FirstCapture)));
    }

    [Test]
    public async Task ReadWindowAsync_BeforeFirstCaptureDoesNotBackdateModernText()
    {
        await SeedDocumentAsync(CorrectionCapture);
        await SeedVersionAsync(FirstCapture, "Original inflation statement", "complete");

        var result = await ReadAsync("2025-01-09T23:59:59+00:00");

        Assert.That(result.Documents, Is.Empty);
        Assert.That(result.Coverage.Available, Is.Zero);
    }

    [Test]
    public async Task ReadWindowAsync_AfterCorrectionRetainsVersionsForFoldLocalAvailability()
    {
        await SeedDocumentAsync(CorrectionCapture);
        await SeedVersionAsync(FirstCapture, "Original inflation statement", "complete");
        await SeedVersionAsync(CorrectionCapture, "Corrected future inflation statement", "complete");

        var result = await ReadAsync("2025-02-20T00:00:00+00:00");

        Assert.That(result.Documents, Has.Length.EqualTo(2));
        Assert.That(result.Documents.Select(document => document.Id).Distinct().Count(), Is.EqualTo(2));
        Assert.That(result.Documents.Select(document => document.Text),
            Is.EqualTo(new[] { "Original inflation statement", "Corrected future inflation statement" }));
    }

    [TestCase("partial")]
    [TestCase("failed")]
    [TestCase("landing_page_only")]
    public async Task ReadWindowAsync_IncompleteExtractionDoesNotBecomeResearchEvidence(string status)
    {
        await SeedDocumentAsync(CorrectionCapture);
        await SeedVersionAsync(FirstCapture, "Truncated inflation statement", status);

        var result = await ReadAsync("2025-02-20T00:00:00+00:00");

        Assert.That(result.Documents, Is.Empty);
    }

    [Test]
    public async Task ReadWindowAsync_OffsetCaptureUsesInstantAndIncludesExactBoundary()
    {
        const string capture = "2025-01-10T01:00:00+02:00";
        await SeedDocumentAsync(CorrectionCapture);
        await SeedVersionAsync(capture, "Original inflation statement", "complete");

        var before = await ReadAsync("2025-01-09T22:59:59+00:00");
        var boundary = await ReadAsync("2025-01-09T23:00:00+00:00");

        Assert.That(before.Documents, Is.Empty);
        Assert.That(boundary.Documents, Has.Length.EqualTo(1));
        Assert.That(boundary.Documents[0].FirstSeenAt, Is.EqualTo(DateTimeOffset.Parse(capture)));
    }

    [Test]
    public async Task ReadWindowAsync_LegacyDocumentWithoutVersionUsesCollectionBound()
    {
        await SeedDocumentAsync(CorrectionCapture);

        var before = await ReadAsync("2025-01-20T00:00:00+00:00");
        var after = await ReadAsync("2025-02-20T00:00:00+00:00");

        Assert.That(before.Documents, Is.Empty);
        Assert.That(after.Documents, Has.Length.EqualTo(1));
        Assert.That(after.Documents[0].FirstSeenAt, Is.EqualTo(DateTimeOffset.Parse(CorrectionCapture)));
    }

    [Test]
    public async Task ReadDocumentsAsync_ArchiveEndpointDoesNotBypassVersionCutoff()
    {
        await SeedDocumentAsync(CorrectionCapture);
        await SeedVersionAsync(FirstCapture, "Original inflation statement", "complete");
        await SeedVersionAsync(CorrectionCapture, "Corrected future inflation statement", "complete");
        using var http = new HttpClient();
        var adapters = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(_database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);

        var documents = await adapters.ReadDocumentsAsync(DateTimeOffset.Parse("2025-01-20T00:00:00+00:00"),
            100, CancellationToken.None);

        Assert.That(documents, Has.Length.EqualTo(1));
        Assert.That(documents[0].Text, Is.EqualTo("Original inflation statement"));
    }

    [Test]
    public async Task ReadWindowAsync_SnapshotAtExactTickDoesNotLeakOneTickEarlier()
    {
        var available = DateTimeOffset.Parse(FirstCapture).AddTicks(1);
        await _archive.SaveAsync(new DocumentSnapshot("snapshot", "https://example.org/snapshot",
            "Captured inflation statement", "example.org", available.AddDays(-1), available, available,
            "archive-capture"), CancellationToken.None);

        var before = await _archive.ReadWindowAsync(available.AddDays(-2), available.AddTicks(-1), 10, CancellationToken.None);
        var boundary = await _archive.ReadWindowAsync(available.AddDays(-2), available, 10, CancellationToken.None);

        Assert.That(before.Documents, Is.Empty);
        Assert.That(boundary.Documents, Has.Length.EqualTo(1));
        Assert.That(boundary.Documents[0].FirstSeenAt, Is.EqualTo(available));
    }

    [TestCase("not-a-date")]
    [TestCase("")]
    public async Task ReadWindowAsync_UnprovenCaptureIsExcludedRatherThanBackdated(string capture)
    {
        await SeedDocumentAsync(CorrectionCapture);
        await using (var db = await _database.OpenConnectionAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = """
                INSERT INTO historical_document_versions(
                    document_id, content_hash, captured_at, extractor_version, extraction_status, text)
                VALUES('fed-document', 'invalid-date', $captured, 'integration-fixture', 'complete', 'Inflation statement');
                """;
            command.Parameters.AddWithValue("$captured", capture);
            await command.ExecuteNonQueryAsync();
        }

        var result = await ReadAsync("2025-02-20T00:00:00+00:00");

        Assert.That(result.Documents, Is.Empty);
    }

    [Test]
    public async Task InitializeAsync_RepeatedUpgradePreservesVersionEvidence()
    {
        await SeedDocumentAsync(CorrectionCapture);
        await SeedVersionAsync(FirstCapture, "Original inflation statement", "complete");

        await HistoricalDocumentIntegritySchema.InitializeAsync(_database.ConnectionString, CancellationToken.None);
        await HistoricalDocumentIntegritySchema.InitializeAsync(_database.ConnectionString, CancellationToken.None);
        var result = await ReadAsync("2025-01-20T00:00:00+00:00");

        Assert.That(result.Documents, Has.Length.EqualTo(1));
        Assert.That(result.Documents[0].Text, Is.EqualTo("Original inflation statement"));
    }

    [Test]
    public async Task ReadWindowAsync_VersionCapturedBeforePublicationCannotBeUsedBeforePublication()
    {
        await SeedDocumentAsync(CorrectionCapture);
        await SeedVersionAsync("2024-12-31T23:00:00+00:00", "Inflation statement", "complete");

        var before = await _archive.ReadWindowAsync(DateTimeOffset.Parse(JanuaryStart).AddDays(-1),
            DateTimeOffset.Parse(JanuaryStart).AddTicks(-1), 10, CancellationToken.None);
        var boundary = await ReadAsync(JanuaryStart);

        Assert.That(before.Documents, Is.Empty);
        Assert.That(boundary.Documents, Has.Length.EqualTo(1));
        Assert.That(boundary.Documents[0].FirstSeenAt, Is.EqualTo(DateTimeOffset.Parse(JanuaryStart)));
    }

    private async Task<ArchiveDataset> ReadAsync(string cutoff)
    {
        var from = DateTimeOffset.Parse(JanuaryStart);
        var to = DateTimeOffset.Parse(cutoff);
        var local = await _archive.ReadWindowAsync(from, to, 100, CancellationToken.None);
        var federated = await new FederatedResearchArchive(_archive, []).ReadWindowAsync(from, to, 100, CancellationToken.None);
        Assert.That(federated.Documents.Select(document => ArchiveDocumentIdentity.Create(document)),
            Is.EqualTo(local.Documents.Select(document => ArchiveDocumentIdentity.Create(document))));
        Assert.That(federated.Coverage.Available, Is.EqualTo(local.Coverage.Available));
        return local;
    }

    private async Task SeedDocumentAsync(string collectedAt)
    {
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO historical_documents(
                id, provider, source_url, published_at, first_available_at, discovered_at,
                text, publisher, extraction_status, retrieved_at)
            VALUES('fed-document', 'fed-rss', 'https://example.org/fed', $published, $published,
                $collected, 'Current corrected inflation statement', 'Federal Reserve', 'complete', $collected);
            """;
        command.Parameters.AddWithValue("$published", DateTimeOffset.Parse(JanuaryStart).ToString("O"));
        command.Parameters.AddWithValue("$collected", DateTimeOffset.Parse(collectedAt).ToString("O"));
        await command.ExecuteNonQueryAsync();
    }

    private async Task SeedVersionAsync(string capturedAt, string text, string status)
    {
        await using var db = await _database.OpenConnectionAsync();
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        await using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO historical_document_versions(
                document_id, content_hash, captured_at, extractor_version, extraction_status, text)
            VALUES('fed-document',$hash,$captured,'integration-fixture',$status,$text);
            INSERT INTO legacy_document_version_provenance(version_id,source_url,publisher,published_at,first_available_at,availability_basis,observed_at)
            SELECT v.id,d.source_url,d.publisher,d.published_at,
                utc_timestamp(MAX(utc_ticks(d.published_at),utc_ticks($captured))),'fixture-capture',$captured
            FROM historical_document_versions v JOIN historical_documents d ON d.id=v.document_id
            WHERE v.document_id='fed-document' AND v.content_hash=$hash;
            """;
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(text));
        command.Parameters.AddWithValue("$captured", DateTimeOffset.Parse(capturedAt).ToString("O"));
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$text", text);
        await command.ExecuteNonQueryAsync();
    }
}
