using System.Text;
using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.HostV6;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class ExactNativeSourceResolutionTests
{
    [Test]
    public async Task GetMacroAsync_CorrectedSeries_ResolvesFrozenVersionAndRejectsMissingOrCorruptSource()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ExactNativeSourceResolutionTests));
        var store = new SqliteMacroSourceStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        await store.SaveAsync("GDP", new(2024, 1, 1), 100, new(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), "ALFRED-vintage", CancellationToken.None);
        var original = (await store.ReadVintagesAsync("GDP", DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None)).Single();
        await store.SaveAsync("GDP", new(2024, 1, 1), 101, new(2025, 2, 1, 0, 0, 0, TimeSpan.Zero), "ALFRED-vintage", CancellationToken.None);
        var reader = new SqliteNativeSourceVersionReader(database.ConnectionString);

        var exact = await reader.GetMacroAsync(original.VersionId, CancellationToken.None);

        Assert.That(exact.Value, Is.EqualTo(100));
        Assert.That(exact.VersionId, Is.EqualTo(original.VersionId));
        Assert.ThrowsAsync<KeyNotFoundException>(() => reader.GetMacroAsync("missing", CancellationToken.None));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "DROP TRIGGER immutable_macro_source_update; UPDATE macro_source_versions SET content_hash='" + new string('B', 64) + "'";
        await command.ExecuteNonQueryAsync();
        Assert.ThrowsAsync<InvalidDataException>(() => reader.GetMacroAsync(original.VersionId, CancellationToken.None));
    }
    [Test]
    public async Task GetMarketAsync_RevisedPrice_ResolvesOriginalVersionAndChecksPayload()
    {
        await using var database = SqliteTestDatabase.Create(nameof(ExactNativeSourceResolutionTests));
        await using var trading = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options);
        await DatabaseBootstrap.InitializeAsync(trading, CancellationToken.None);
        var at = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var original = new MarketBarInput("SPY", at, 100, 105, 95, 100, 1000, "Provider");
        await repository.UpsertAsync([original], CancellationToken.None);
        var version = (await repository.ReadRevisionsAsync("SPY", DateTimeOffset.UtcNow, CancellationToken.None)).Single();
        await repository.UpsertAsync([original with { Close = 101 }], CancellationToken.None);
        var reader = new SqliteNativeSourceVersionReader(database.ConnectionString);

        var resolved = await reader.GetMarketAsync(version.Id, CancellationToken.None);

        Assert.That(resolved.Close, Is.EqualTo(100));
        Assert.That(resolved.VersionId, Is.EqualTo(version.Id));
        Assert.ThrowsAsync<KeyNotFoundException>(() => reader.GetMarketAsync("missing", CancellationToken.None));
        await using var db = await database.OpenConnectionAsync();
        await using var corrupt = db.CreateCommand();
        corrupt.CommandText = "DROP TRIGGER immutable_market_revision; UPDATE market_bar_revisions SET data_hash='" + new string('B', 64) + "'";
        await corrupt.ExecuteNonQueryAsync();
        Assert.ThrowsAsync<InvalidDataException>(() => reader.GetMarketAsync(version.Id, CancellationToken.None));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task GetDocumentAndNewsAsync_ExactStoredSources_LoadsFullUnicodeTextAndNativeRowAfterRestart(bool external)
    {
        await using var database = SqliteTestDatabase.Create(nameof(ExactNativeSourceResolutionTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var captured = DateTimeOffset.UtcNow;
        const string url = "https://example.org/report";
        const string archive = "https://data.gdeltproject.org/events/20250101.export.CSV.zip";
        var provenance = new SqliteDocumentProvenanceStore(database.ConnectionString);
        var columns = Enumerable.Repeat("", 58).ToArray();
        columns[0] = "123";
        columns[1] = "20240101";
        columns[56] = "20250101";
        columns[57] = url;
        using var archiveBytes = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(archiveBytes, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(zip.CreateEntry("20250101.export.CSV").Open(), Encoding.UTF8);
            writer.WriteLine(string.Join('\t', columns));
        }
        await provenance.SaveCaptureAsync(new("events", archive, archive, captured, 200, "application/zip", null, null, archiveBytes.ToArray(), true, null), CancellationToken.None);
        var news = new SqliteNewsSourceStore(database.ConnectionString);
        await news.SaveGdeltAsync(string.Join('\t', columns), "events", CancellationToken.None);
        var source = (await news.ReadEventsAsync(DateTimeOffset.UtcNow, "StrictObservedAsOf", 10, CancellationToken.None)).Single();
        const string text = "Économie 🇫🇷 complete evidence and FINAL_PARAGRAPH";
        var attempt = await provenance.BeginAttemptAsync(url, "fixture-v1", captured, CancellationToken.None);
        await provenance.SaveCaptureAsync(new("document", url, url, captured, 200, "text/html", null, null, Encoding.UTF8.GetBytes(text), true, null), CancellationToken.None);
        await using var db = await database.OpenConnectionAsync();
        long version;
        await using (var transaction = (SqliteTransaction)await db.BeginTransactionAsync())
        {
            await using var seed = db.CreateCommand();
            seed.Transaction = transaction;
            seed.CommandText = "INSERT INTO historical_documents(id,provider,source_url,published_at,first_available_at,discovered_at,text,publisher) VALUES('exact-doc','fixture',$url,$at,$at,$at,$text,'fixture')";
            seed.Parameters.AddWithValue("$url", url);
            seed.Parameters.AddWithValue("$at", captured.ToString("O"));
            seed.Parameters.AddWithValue("$text", text);
            await seed.ExecuteNonQueryAsync();
            version = await DocumentVersionWriter.AppendAsync(db, transaction, "exact-doc", url, captured, captured, text, "article", "complete",
                "fixture-v1", "document", attempt, "live-capture", "document-extracted", "document", CancellationToken.None,
                storageOptions: new DocumentTextStorageOptions { EnableExternalTextWrites = external, ExternalTextThresholdBytes = 1 },
                extractionManifest: new("html", true, null, null, 0, 0, false, new string('A', 64), []));
            await transaction.CommitAsync();
        }
        var reader = new SqliteNativeSourceVersionReader(database.ConnectionString);

        var document = await reader.GetDocumentAsync("exact-doc:extraction:" + version, CancellationToken.None);
        var resolvedEvent = await reader.GetNewsEventAsync(source.VersionId, CancellationToken.None);

        Assert.That(document.Text, Is.EqualTo(text));
        Assert.That(document.SourceUrl, Is.EqualTo(url));
        Assert.That(document.ContentHash, Is.EqualTo(ContentFingerprint.ComputeSha256Hex(text)));
        Assert.That(resolvedEvent.RawLine, Is.EqualTo(source.RawLine));
        Assert.ThrowsAsync<KeyNotFoundException>(() => reader.GetDocumentAsync("missing", CancellationToken.None));
        Assert.ThrowsAsync<KeyNotFoundException>(() => reader.GetNewsEventAsync("missing", CancellationToken.None));
    }
}
