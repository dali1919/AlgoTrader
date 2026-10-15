using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using System.IO.Compression;
using System.Text;

namespace AlgoTrader.IntegrationTests;

public sealed class VerifiedInputSnapshotTests
{
    [Test]
    public async Task FreezeAsync_ExactNativeNewsVersion_SealsReplayAndRejectsChangedUnknownOrMisdatedInputs()
    {
        await using var database = SqliteTestDatabase.Create(nameof(VerifiedInputSnapshotTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var observed = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var news = new SqliteNewsSourceStore(database.ConnectionString, new EvidenceTestClock(observed));
        await news.InitializeAsync(CancellationToken.None);
        var columns = Enumerable.Repeat("", 58).ToArray();
        columns[0] = "123"; columns[1] = "20240101"; columns[56] = "20250101"; columns[57] = "https://example.org/article";
        var secondColumns = columns.ToArray();
        secondColumns[0] = "124";
        var secondRow = string.Join('\t', secondColumns);
        using var archiveBytes = new MemoryStream();
        using (var archive = new ZipArchive(archiveBytes, ZipArchiveMode.Create, true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("20250101.export.CSV").Open(), Encoding.UTF8);
            writer.WriteLine(string.Join('\t', columns));
            writer.WriteLine(secondRow);
        }
        await new SqliteDocumentProvenanceStore(database.ConnectionString).SaveCaptureAsync(new("archive", "https://data.gdeltproject.org/events/20250101.export.CSV.zip",
            "https://data.gdeltproject.org/events/20250101.export.CSV.zip", observed, 200, "application/zip", null, null, archiveBytes.ToArray(), true, null), CancellationToken.None);
        await news.SaveGdeltAsync(string.Join('\t', columns), "archive", CancellationToken.None);
        await news.SaveGdeltAsync(secondRow, "archive", CancellationToken.None);
        var events = await news.ReadEventsAsync(observed, "StrictObservedAsOf", 10, CancellationToken.None);
        var source = events.Single(row => row.GlobalEventId == "123");
        var reference = new AnalysisDataReference("news-event", source.VersionId, ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(source)), source.AvailableAtUtc);
        var context = new AnalysisContext("snapshot", observed, 5, "days", "StrictObservedAsOf", "native-source-v1", ["SPY"], [reference], "test-v1", new string('A', 64));
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);

        var contracts = new SqliteAgentContractStore(database.ConnectionString);
        var unfrozen = context with { RequestKey = "unfrozen-native-input" };
        await contracts.SaveContextAsync(unfrozen, CancellationToken.None);
        var missingSnapshot = Assert.ThrowsAsync<ArgumentException>(() => contracts.SaveResultAsync(new("unfrozen-result", "News", unfrozen,
            "complete", "News/v1", "{}", observed, [], []), CancellationToken.None));
        Assert.That(missingSnapshot!.Message, Does.Contain("frozen"));
        var first = await snapshots.FreezeAsync(context, CancellationToken.None);
        await contracts.SaveResultAsync(new("frozen-result", "News", context, "complete", "News/v1", "{}", observed, [], []), CancellationToken.None);
        var repeated = await snapshots.FreezeAsync(context, CancellationToken.None);
        var restarted = await new SqliteInputSnapshotStore(database.ConnectionString).ReadAsync(first.Id, CancellationToken.None);

        Assert.That(repeated.ContentHash, Is.EqualTo(first.ContentHash));
        Assert.That(restarted!.Context.Inputs.Single().VersionId, Is.EqualTo(source.VersionId));
        Assert.That(restarted.RecordedAtUtc, Is.EqualTo(first.RecordedAtUtc));
        Assert.ThrowsAsync<InvalidOperationException>(() => snapshots.FreezeAsync(context with { Horizon = 10 }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "unknown", Inputs = [reference with { VersionId = "missing" }] }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "wrong-date", Inputs = [reference with { AvailableAtUtc = reference.AvailableAtUtc.AddDays(-1) }] }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "future", AsOfUtc = observed.AddTicks(-1) }, CancellationToken.None));
        Assert.That(await snapshots.ReadAsync("missing", CancellationToken.None), Is.Null);
        var second = events.Single(row => row.GlobalEventId == "124");
        var multi = await snapshots.FreezeAsync(context with { RequestKey = "shared-archive",
            Inputs = [reference, new("news-event", second.VersionId, ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(second)), second.AvailableAtUtc)] }, CancellationToken.None);
        Assert.That(multi.Context.Inputs, Has.Length.EqualTo(2));
        columns[0] = "125";
        await news.SaveGdeltAsync(string.Join('\t', columns), "archive", CancellationToken.None);
        var invented = (await news.ReadEventsAsync(observed, "StrictObservedAsOf", 10, CancellationToken.None)).Single(row => row.GlobalEventId == "125");
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "absent-archive-row",
            Inputs = [reference, new("news-event", invented.VersionId, ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(invented)), invented.AvailableAtUtc)] }, CancellationToken.None));
    }
}
