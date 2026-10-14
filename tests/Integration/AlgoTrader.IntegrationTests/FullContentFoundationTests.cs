using System.Text;
using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class FullContentFoundationTests
{
    [Test]
    public async Task SaveCaptureAsync_LargerThanLegacyBlobLimit_PreservesAllBytesAndExistingCaptureIdentity()
    {
        await using var database = SqliteTestDatabase.Create(nameof(FullContentFoundationTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var store = new SqliteDocumentProvenanceStore(database.ConnectionString);
        var bytes = new byte[20_000_001];
        bytes[^1] = 123;
        var capture = new DocumentFetchCapture("large", "https://example.org/file.pdf", "https://example.org/file.pdf",
            DateTimeOffset.UtcNow, 200, "application/pdf", null, null, bytes, true, null);

        await store.SaveCaptureAsync(capture, CancellationToken.None);
        var restored = await store.GetCaptureAsync(capture.Id, CancellationToken.None);

        Assert.That(restored!.RawBytes, Is.EqualTo(bytes));
        Assert.That(restored.RawComplete, Is.True);
        await store.SaveCaptureAsync(capture, CancellationToken.None);
        Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveCaptureAsync(capture with { RawBytes = new byte[bytes.Length] }, CancellationToken.None));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task SaveCaptureAsync_PartialCaptureBodyPresenceChanged_RejectsMutationOfExistingCapture(bool originallyHasBody)
    {
        await using var database = SqliteTestDatabase.Create(nameof(FullContentFoundationTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var store = new SqliteDocumentProvenanceStore(database.ConnectionString);
        var bytes = new byte[20_000_001];
        var capture = new DocumentFetchCapture("partial", "https://example.org/file.pdf", "https://example.org/file.pdf",
            DateTimeOffset.UtcNow, 200, "application/pdf", null, null, originallyHasBody ? bytes : null, false, "Incomplete response");
        await store.SaveCaptureAsync(capture, CancellationToken.None);

        Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveCaptureAsync(capture with
        {
            RawBytes = originallyHasBody ? null : bytes
        }, CancellationToken.None));
    }

    [Test]
    public async Task InitializeAsync_AdditiveContentMigration_PreservesVersionOneChecksumAndInstallsExternalStorage()
    {
        await using var database = SqliteTestDatabase.Create(nameof(FullContentFoundationTests));
        using var http = new HttpClient();
        var adapter = new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT checksum FROM data_model_migrations WHERE component='document-provenance' AND version=1";
        var checksum = await command.ExecuteScalarAsync();

        await new SqliteDocumentProvenanceStore(database.ConnectionString).InitializeAsync(CancellationToken.None);

        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(checksum));
        command.CommandText = "SELECT COUNT(*) FROM data_model_migrations WHERE component='document-provenance' AND version=2";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='document_content_payloads'";
        Assert.That(Convert.ToInt64(await command.ExecuteScalarAsync()), Is.EqualTo(1));
    }
}
