using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class NativeNewsSourceTests
{
    [Test]
    public async Task SaveGdeltAsync_SharedArticleAndRevision_PreservesNativeFieldsAndObservedCutoff()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NativeNewsSourceTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var observed = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await new SqliteDocumentProvenanceStore(database.ConnectionString).SaveCaptureAsync(new("archive", "https://data.gdeltproject.org/events/20250101.export.CSV.zip",
            "https://data.gdeltproject.org/events/20250101.export.CSV.zip", observed, 200, "application/zip", null, null, [1], true, null), CancellationToken.None);
        var store = new SqliteNewsSourceStore(database.ConnectionString, new EvidenceTestClock(observed));
        await store.InitializeAsync(CancellationToken.None);
        var columns = Enumerable.Repeat("", 58).ToArray();
        columns[0] = "123"; columns[1] = "20240101"; columns[56] = "20250101"; columns[57] = "https://example.org/article";
        columns[6] = "ACTOR"; columns[26] = "051"; columns[30] = "3.4"; columns[31] = "12"; columns[34] = "-2.5";
        var row = string.Join('\t', columns);

        await store.SaveGdeltAsync(row, "archive", CancellationToken.None);
        await store.SaveGdeltAsync(row, "archive", CancellationToken.None);
        columns[0] = "124";
        await store.SaveGdeltAsync(string.Join('\t', columns), "archive", CancellationToken.None);
        var events = await store.ReadEventsAsync(observed, "HistoricalReconstruction", 10, CancellationToken.None);

        Assert.That(events, Has.Length.EqualTo(2));
        Assert.That(events.Select(value => value.ArticleUrl).Distinct().Count(), Is.EqualTo(1));
        Assert.That(events[0].Goldstein, Is.EqualTo(3.4));
        Assert.That(events[0].AverageTone, Is.EqualTo(-2.5));
        Assert.That(events[0].RawLine.Split('\t'), Has.Length.EqualTo(58));
        Assert.That(await store.ReadEventsAsync(observed.AddTicks(-1), "StrictObservedAsOf", 10, CancellationToken.None), Is.Empty);
        Assert.That(await store.ReadEventsAsync(observed, "StrictObservedAsOf", 10, CancellationToken.None), Has.Length.EqualTo(2));
        Assert.ThrowsAsync<ArgumentException>(() => store.ReadEventsAsync(observed, "unknown", 10, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => store.SaveGdeltAsync("bad", "archive", CancellationToken.None));
    }
    [Test]
    public async Task SaveGdeltAsync_CaptureFromAfterLocalObservation_RejectsContradictoryTemporalEvidence()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NativeNewsSourceTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var observed = DateTimeOffset.UtcNow;
        var url = "https://data.gdeltproject.org/events/20250101.export.CSV.zip";
        await new SqliteDocumentProvenanceStore(database.ConnectionString).SaveCaptureAsync(new("future-archive", url, url,
            observed.AddDays(1), 200, "application/zip", null, null, [1], true, null), CancellationToken.None);
        var columns = Enumerable.Repeat("", 58).ToArray();
        columns[0] = "123";
        columns[1] = "20240101";
        columns[56] = "20250101";
        columns[57] = "https://example.org/article";
        var store = new SqliteNewsSourceStore(database.ConnectionString, new EvidenceTestClock(observed));

        Assert.ThrowsAsync<ArgumentException>(() => store.SaveGdeltAsync(string.Join('\t', columns), "future-archive", CancellationToken.None));
        Assert.That(await store.ReadEventsAsync(observed, "StrictObservedAsOf", 10, CancellationToken.None), Is.Empty);
    }
}
