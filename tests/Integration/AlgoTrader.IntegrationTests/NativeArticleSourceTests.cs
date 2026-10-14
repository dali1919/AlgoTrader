using System.Text;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class NativeArticleSourceTests
{
    [Test]
    public async Task ReadArticleAsync_TwoEventsShareArchiveText_ResolvesOneVersionAndNeverFallsBackToLive()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NativeArticleSourceTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        var provenance = new SqliteDocumentProvenanceStore(database.ConnectionString);
        var captured = DateTimeOffset.UtcNow;
        const string url = "https://example.org/article";
        const string archiveUrl = "https://data.gdeltproject.org/events/20250101.export.CSV.zip";
        await provenance.SaveCaptureAsync(new("events", archiveUrl, archiveUrl, captured, 200, "application/zip", null, null, [1], true, null), CancellationToken.None);
        var store = new SqliteNewsSourceStore(database.ConnectionString);
        var columns = Enumerable.Repeat("", 58).ToArray();
        columns[0] = "123";
        columns[1] = "20240101";
        columns[56] = "20250101";
        columns[57] = url;
        await store.SaveGdeltAsync(string.Join('\t', columns), "events", CancellationToken.None);
        columns[0] = "124";
        await store.SaveGdeltAsync(string.Join('\t', columns), "events", CancellationToken.None);
        var events = await store.ReadEventsAsync(DateTimeOffset.UtcNow, "StrictObservedAsOf", 10, CancellationToken.None);
        var articles = new SqliteNewsArticleReader(database.ConnectionString);
        var missing = await articles.ReadArticleAsync(events[0].VersionId, DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);
        Assert.That(missing!.Status, Is.EqualTo("unavailable"));
        Assert.That(missing.TextVersionId, Is.Null);
        var journal = new SqliteDocumentIngestionStore(database.ConnectionString);
        var run = await journal.BeginRunAsync("commoncrawl", "extract", "{}", CancellationToken.None);
        var attempt = await provenance.BeginAttemptAsync(url, "commoncrawl-warc-v4-full-text", captured, CancellationToken.None);
        var item = await journal.BeginItemAsync(run, "warc", url, "{}", CancellationToken.None, id: attempt);
        var capture = new DocumentFetchCapture("article", url, url, captured, 200, "text/html", null, null, Encoding.UTF8.GetBytes("<article>Archived full text LAST_PARAGRAPH</article>"), true, null);
        await provenance.SaveCaptureAsync(capture, CancellationToken.None);
        await journal.AttachCaptureAsync(item, capture.Id, CancellationToken.None);
        var archivedAt = new DateTimeOffset(2025, 1, 2, 0, 0, 0, TimeSpan.Zero);
        await new ArchiveDocumentProjectionStore(database.ConnectionString).SaveAsync(new(item, attempt, capture), "article-doc", "commoncrawl-warc", url,
            archivedAt, "Archived full text LAST_PARAGRAPH", "example.org", "commoncrawl-warc-v4-full-text", true, CancellationToken.None);

        var first = await articles.ReadArticleAsync(events[0].VersionId, DateTimeOffset.UtcNow.AddSeconds(1), "StrictObservedAsOf", CancellationToken.None);
        var second = await articles.ReadArticleAsync(events[1].VersionId, DateTimeOffset.UtcNow.AddSeconds(1), "StrictObservedAsOf", CancellationToken.None);

        Assert.That(first!.Status, Is.EqualTo("complete"));
        Assert.That(second!.TextVersionId, Is.EqualTo(first.TextVersionId));
        Assert.That(first.AvailableAtUtc, Is.EqualTo(archivedAt));
        Assert.That(await new VerifiedDocumentContentReader(database.ConnectionString).ReadTextAsync(first.TextVersionId!, CancellationToken.None), Does.EndWith("LAST_PARAGRAPH"));
        Assert.That((await articles.ReadArticleAsync(events[0].VersionId, archivedAt, "HistoricalReconstruction", CancellationToken.None))!.Status, Is.EqualTo("complete"));
        Assert.That(await articles.ReadArticleAsync(events[0].VersionId, captured.AddTicks(-1), "StrictObservedAsOf", CancellationToken.None), Is.Null);
        Assert.ThrowsAsync<ArgumentException>(() => articles.ReadArticleAsync(events[0].VersionId, captured, "unknown", CancellationToken.None));
    }
}
