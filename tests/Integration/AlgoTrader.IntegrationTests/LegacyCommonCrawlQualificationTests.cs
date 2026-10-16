using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class LegacyCommonCrawlQualificationTests
{
    [Test]
    public async Task FindAsync_RetainedLegacyArcDescriptors_ReportsUnsupportedFormatAndPreservesReplayEvidence()
    {
        // Arrange
        await using var database = SqliteTestDatabase.Create(nameof(LegacyCommonCrawlQualificationTests));
        var rows = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "tests", "Integration", "AlgoTrader.IntegrationTests", "Fixtures", "CommonCrawl", "legacy-arc-index.ndjson"));
        using var http = new HttpClient(new ArchiveLookupResponseHandler(request => new(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(request.RequestUri!.AbsolutePath == "/collinfo.json"
                ? "[{\"id\":\"CC-MAIN-2012\",\"cdx-api\":\"https://index.commoncrawl.org/CC-MAIN-2012-index\"}]"
                : request.RequestUri.Query.Contains("showNumPages=true", StringComparison.Ordinal) ? "{\"pages\":1}" : rows)
        }));
        var store = new SqliteDocumentCollectionStore(database.ConnectionString);
        var adapter = new HistoricalDocumentAdapters(http, store, NullLogger<HistoricalDocumentAdapters>.Instance);
        await adapter.InitializeAsync(CancellationToken.None);

        // Act
        var result = await adapter.FindCommonCrawlCapturesAsync(new("http://en.wikipedia.org/wiki/Inflation", FromYear: 2008, ToYear: 2012), CancellationToken.None);

        // Assert
        Assert.That(result.Captures, Is.Empty, "ARC records must not be represented as validated WARC captures.");
        Assert.That(result.RetrievalStatus, Is.EqualTo("partial"));
        Assert.That(result.Indexes.Single().Reason, Does.Contain("UnsupportedLegacyArcFormat"));
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM document_ingestion_outcomes WHERE reason='UnsupportedLegacyArcFormat' AND status='quarantined'";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(rows.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length));
        command.CommandText = "SELECT payload_json FROM document_ingestion_items WHERE kind='cc-index-row'";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.That(await reader.ReadAsync(), Is.True);
        using var payload = JsonDocument.Parse(reader.GetString(0));
        Assert.That(payload.RootElement.GetProperty("RawLine").GetString(), Does.Contain(".arc.gz"));
        await reader.DisposeAsync();
        command.CommandText = "SELECT id FROM document_ingestion_items WHERE kind='cc-index-row' LIMIT 1";
        var itemId = (string)(await command.ExecuteScalarAsync())!;
        var replay = new DocumentIngestionReplayService(store, adapter,
            new CommonCrawlWarcReader(http, store, NullLogger<CommonCrawlWarcReader>.Instance));
        var replayed = await replay.ReplayAsync(new DocumentReplayRequest(itemId, "legacy-arc-replay"), CancellationToken.None);
        Assert.That(replayed.Pending, Is.Zero);
        Assert.That(replayed.Quarantined, Is.EqualTo(11), "Raw replay must retain the explicit unsupported outcome.");
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AlgoTrader.sln")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not locate AlgoTrader.sln from the test assembly.");
    }

}
