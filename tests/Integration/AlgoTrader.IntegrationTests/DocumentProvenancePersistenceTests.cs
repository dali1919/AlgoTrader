using System.Text;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class DocumentProvenancePersistenceTests
{
    private static readonly DateTimeOffset First = new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Url = "https://www.federalreserve.gov/example.htm";
    private SqliteTestDatabase _database = null!;
    private SqliteDocumentProvenanceStore _store = null!;

    [SetUp]
    public async Task SetUpAsync()
    {
        _database = SqliteTestDatabase.Create(nameof(DocumentProvenancePersistenceTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, _database.ConnectionString, NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        _store = new(_database.ConnectionString);
        await _store.InitializeAsync(CancellationToken.None);
    }

    [TearDown]
    public async Task TearDownAsync() => await _database.DisposeAsync();

    [Test]
    public async Task SaveCaptureAsync_ReplayAndIndependentFetches_DeduplicatesBytesWithoutConflatingCaptures()
    {
        var capture = Capture("first");
        await _store.SaveCaptureAsync(capture, CancellationToken.None);
        await _store.SaveCaptureAsync(capture, CancellationToken.None);
        await _store.SaveCaptureAsync(capture with { Id = "second", CapturedAt = First.AddDays(1) }, CancellationToken.None);
        var restarted = new SqliteDocumentProvenanceStore(_database.ConnectionString);
        await restarted.InitializeAsync(CancellationToken.None);

        var loaded = await restarted.GetCaptureAsync("first", CancellationToken.None);

        Assert.That(loaded!.RawBytes, Is.EqualTo(capture.RawBytes));
        Assert.That(loaded.CapturedAt, Is.EqualTo(First));
        Assert.That(await restarted.GetCaptureAsync("missing", CancellationToken.None), Is.Null);
        Assert.ThrowsAsync<InvalidOperationException>(() => _store.SaveCaptureAsync(capture with { Error = "Changed" }, CancellationToken.None));
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM document_raw_blobs;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = "SELECT COUNT(*) FROM document_fetch_captures;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(2));
    }

    [Test]
    public async Task CompleteAttemptAsync_FailedExtractionAndNotModified_RetainsDistinctOutcomes()
    {
        var attempt = await _store.BeginAttemptAsync(Url, "extractor-v1", First, CancellationToken.None);
        await _store.SaveCaptureAsync(Capture("pdf-failure"), CancellationToken.None);
        var failed = new DocumentExtractionResult(attempt, "pdf-failure", First.AddSeconds(1), "failed", "PdfParse");

        await _store.CompleteAttemptAsync(failed, CancellationToken.None);
        await _store.CompleteAttemptAsync(failed, CancellationToken.None);
        var cached = await _store.BeginAttemptAsync(Url, "extractor-v1", First.AddDays(1), CancellationToken.None);
        await _store.SaveCaptureAsync(Capture("304") with { CapturedAt = First.AddDays(1), RawBytes = null, RawComplete = false, HttpStatus = 304 }, CancellationToken.None);
        await _store.CompleteAttemptAsync(new(cached, "304", First.AddDays(1), "not_modified", null), CancellationToken.None);

        Assert.ThrowsAsync<InvalidOperationException>(() => _store.CompleteAttemptAsync(failed with { Status = "complete", Error = null }, CancellationToken.None));
        Assert.That((await _store.GetCaptureAsync("304", CancellationToken.None))!.RawBytes, Is.Null);
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT status FROM document_attempt_results ORDER BY finished_ticks;";
        var statuses = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            statuses.Add(reader.GetString(0));
        }
        Assert.That(statuses, Is.EqualTo(new[] { "failed", "not_modified" }));
    }

    [Test]
    public async Task SaveCaptureAsync_InvalidCompleteBodyAndCancellation_DoNotWriteData()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAsync<ArgumentException>(() => _store.SaveCaptureAsync(Capture("invalid") with { RawBytes = null }, CancellationToken.None));
        Assert.CatchAsync<OperationCanceledException>(() => _store.BeginAttemptAsync(Url, "extractor", First, cancellation.Token));
        Assert.ThrowsAsync<ArgumentException>(() => _store.CompleteAttemptAsync(new("missing", "missing", First, "failed", "Error"), CancellationToken.None));

        Assert.That(await _store.GetCaptureAsync("invalid", CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task SaveCaptureAsync_FailedCaptureInsert_RollsBackNewRawBlob()
    {
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "CREATE TRIGGER reject_capture BEFORE INSERT ON document_fetch_captures BEGIN SELECT RAISE(ABORT,'Injected failure'); END;";
        await command.ExecuteNonQueryAsync();

        Assert.ThrowsAsync<SqliteException>(() => _store.SaveCaptureAsync(Capture("rejected"), CancellationToken.None));

        command.CommandText = "SELECT COUNT(*) FROM document_raw_blobs;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.Zero);
    }

    [Test]
    public async Task GetCaptureAsync_ImmutableBytesAndCorruption_RejectsTamperedPayload()
    {
        await _store.SaveCaptureAsync(Capture("first"), CancellationToken.None);
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "UPDATE document_raw_blobs SET body=X'00';";

        Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync());
        command.CommandText = "DROP TRIGGER immutable_document_blob_update; UPDATE document_raw_blobs SET body=zeroblob(byte_count);";
        await command.ExecuteNonQueryAsync();

        Assert.ThrowsAsync<InvalidDataException>(() => _store.GetCaptureAsync("first", CancellationToken.None));
    }

    private static DocumentFetchCapture Capture(string id) => new(id, Url, Url, First, 200, "text/html", null, null,
        Encoding.UTF8.GetBytes("<p>Original raw bytes</p>"), true, null);
}
