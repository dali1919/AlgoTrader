using System.Text;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class DocumentIngestionPersistenceTests
{
    private const string Url = "https://example.org/source";

    [Test]
    public async Task InitializeAsync_ExistingDocumentsAndRestart_PreservesDataAndPendingItems()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionPersistenceTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, database.ConnectionString, NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var run = await store.BeginRunAsync("fixture", "import", "{}", CancellationToken.None, "stable-run");
        var item = await store.BeginItemAsync(run, "fixture", Url, "{}", CancellationToken.None);
        var restarted = new SqliteDocumentIngestionStore(database.ConnectionString);

        await restarted.InitializeAsync(CancellationToken.None);
        var loaded = await restarted.GetItemAsync(item, CancellationToken.None);
        var summary = await restarted.GetRunAsync(run, CancellationToken.None);

        Assert.That(loaded!.Status, Is.EqualTo("pending"));
        Assert.That(summary!.Pending, Is.EqualTo(1));
        Assert.That(summary.FinishedAt, Is.Null);
        Assert.That(await restarted.GetItemAsync("missing", CancellationToken.None), Is.Null);
        Assert.That(await restarted.GetRunAsync("missing", CancellationToken.None), Is.Null);
        Assert.ThrowsAsync<SqliteException>(() => restarted.FinishRunAsync(run, CancellationToken.None));
        Assert.That(await restarted.BeginRunAsync("fixture", "import", "{}", CancellationToken.None, "stable-run"), Is.EqualTo(run));
        Assert.ThrowsAsync<InvalidOperationException>(() => restarted.BeginRunAsync("fixture", "import", "{\"changed\":true}", CancellationToken.None, "stable-run"));
    }

    [Test]
    public async Task CompleteItemAsync_QuarantineAndReplay_ProtectsImmutableJournalAndForeignKeys()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionPersistenceTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, database.ConnectionString, NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var run = await store.BeginRunAsync("fixture", "import", "{}", CancellationToken.None);
        var item = await store.BeginItemAsync(run, "fixture", Url, "{}", CancellationToken.None);
        var provenance = new SqliteDocumentProvenanceStore(database.ConnectionString);
        await provenance.SaveCaptureAsync(new("capture", Url, Url, DateTimeOffset.UtcNow, 200, "text/html", null, null,
            Encoding.UTF8.GetBytes("raw"), true, null), CancellationToken.None);

        await store.AttachCaptureAsync(item, "capture", CancellationToken.None);
        await store.AttachCaptureAsync(item, "capture", CancellationToken.None);
        await store.CompleteItemAsync(item, "quarantined", "ParseError", CancellationToken.None);
        await store.CompleteItemAsync(item, "quarantined", "ParseError", CancellationToken.None);
        await store.FinishRunAsync(run, CancellationToken.None);
        var issues = await store.ReadItemsAsync(run, true, 10, CancellationToken.None);

        Assert.That(issues.Single().Reason, Is.EqualTo("ParseError"));
        Assert.That((await store.GetRunAsync(run, CancellationToken.None))!.Quarantined, Is.EqualTo(1));
        Assert.ThrowsAsync<InvalidOperationException>(() => store.CompleteItemAsync(item, "accepted", null, CancellationToken.None));
        Assert.ThrowsAsync<InvalidOperationException>(() => store.AttachCaptureAsync(item, "other", CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => store.CompleteItemAsync(item, "quarantined", null, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.ReadItemsAsync(run, false, 0, CancellationToken.None));
        Assert.ThrowsAsync<SqliteException>(() => store.BeginItemAsync(run, "fixture", Url, "{}", CancellationToken.None));
        Assert.ThrowsAsync<SqliteException>(() => store.BeginItemAsync("missing", "fixture", Url, "{}", CancellationToken.None));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        foreach (var table in new[] { "runs", "items", "captures", "outcomes", "run_results" })
        {
            command.CommandText = "DELETE FROM document_ingestion_" + table;
            Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync());
        }
    }

    [Test]
    public async Task BeginItemAsync_InvalidInputsAndCancellation_DoNotPersistItems()
    {
        await using var database = SqliteTestDatabase.Create(nameof(DocumentIngestionPersistenceTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, database.ConnectionString, NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var store = new SqliteDocumentIngestionStore(database.ConnectionString);
        var run = await store.BeginRunAsync("fixture", "import", "{}", CancellationToken.None);

        Assert.ThrowsAsync<ArgumentException>(() => store.BeginItemAsync(run, "fixture", "http://example.org", "{}", CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => store.BeginItemAsync(run, "fixture", Url, new string('x', 131073), CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => store.BeginRunAsync(new string('x', 129), "import", "{}", CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.CatchAsync<OperationCanceledException>(() => store.BeginItemAsync(run, "fixture", Url, "{}", canceled.Token));
        Assert.That(await store.ReadItemsAsync(run, false, 10, CancellationToken.None), Is.Empty);
    }
}
