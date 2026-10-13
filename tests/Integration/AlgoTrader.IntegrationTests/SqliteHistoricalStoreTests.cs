using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class SqliteHistoricalStoreTests
{
    [Test]
    public async Task EventsAsync_UsesStrictFirstKnownCutoffAndEventUpserts()
    {
        var (store, path) = CreateStore();
        var knownAt = new DateTimeOffset(2025, 1, 2, 12, 0, 0, TimeSpan.Zero);
        try
        {
            await store.InitializeAsync(CancellationToken.None);
            await store.InitializeAsync(CancellationToken.None);
            var original = Event("event-1", "policy", knownAt);
            await store.UpsertEventAsync(original, CancellationToken.None);
            await store.UpsertEventAsync(original with { Category = "monetary-policy", Surprise = 0.4 });

            var beforeKnown = await store.EventsAsync(knownAt, CancellationToken.None);
            var afterKnown = await store.EventsAsync(knownAt.AddTicks(1), CancellationToken.None);

            Assert.That(beforeKnown, Is.Empty);
            Assert.That(afterKnown, Has.Count.EqualTo(1));
            Assert.That(afterKnown[0].Category, Is.EqualTo("monetary-policy"));
            Assert.That(afterKnown[0].Surprise, Is.EqualTo(0.4));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Test]
    public async Task BarsAsync_UpsertsPricesAndAppliesExclusiveAsOfFiltering()
    {
        var (store, path) = CreateStore();
        var start = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        try
        {
            await store.InitializeAsync(CancellationToken.None);
            await store.UpsertBarsAsync(new[]
            {
                new HistoricalBar("AAA", start, 100),
                new HistoricalBar("AAA", start.AddDays(1), 101),
                new HistoricalBar("AAA", start, 99)
            }, CancellationToken.None);

            var beforeSecondBar = await store.BarsAsync("AAA", start.AddDays(1), CancellationToken.None);
            var throughSecondBar = await store.BarsAsync("AAA", start.AddDays(2), CancellationToken.None);
            var otherSymbol = await store.BarsAsync("BBB", start.AddDays(2), CancellationToken.None);

            Assert.That(beforeSecondBar, Has.Count.EqualTo(1));
            Assert.That(beforeSecondBar[0].Close, Is.EqualTo(99));
            Assert.That(throughSecondBar, Has.Count.EqualTo(2));
            Assert.That(otherSymbol, Is.Empty);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Test]
    public async Task UpsertBarsAsync_InvalidPrice_RollsBackTheWholeBatch()
    {
        var (store, path) = CreateStore();
        var start = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        try
        {
            await store.InitializeAsync(CancellationToken.None);

            Assert.ThrowsAsync<ArgumentException>(async () =>
            {
                await store.UpsertBarsAsync(new[]
                {
                    new HistoricalBar("AAA", start, 100),
                    new HistoricalBar("AAA", start.AddDays(1), double.NaN)
                }, CancellationToken.None);
            });

            var bars = await store.BarsAsync("AAA", start.AddDays(2), CancellationToken.None);
            Assert.That(bars, Is.Empty);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    [Test]
    public async Task AnalogsAsync_FiltersCategoryAvailabilityAndMissingContexts()
    {
        var (store, path) = CreateStore();
        var knownAt = new DateTimeOffset(2025, 1, 2, 12, 0, 0, TimeSpan.Zero);
        try
        {
            await store.InitializeAsync(CancellationToken.None);
            var observed = Event("observed", "policy", knownAt);
            var missingContext = Event("missing-context", "policy", knownAt.AddDays(1));
            var wrongCategory = Event("earnings", "earnings", knownAt.AddDays(1));
            var future = Event("future", "policy", knownAt.AddDays(5));
            foreach (var historicalEvent in new[] { observed, missingContext, wrongCategory, future })
            {
                await store.UpsertEventAsync(historicalEvent, CancellationToken.None);
            }

            var context = new HistoricalContext(observed.Id, 2, 3, 4, 0.6, "tightening");
            await store.UpsertContextAsync(context, CancellationToken.None);
            await store.UpsertContextAsync(context with { Inflation = 2.5, Regime = "easing" }, CancellationToken.None);

            var analogs = await store.AnalogsAsync(knownAt.AddDays(3), "POLICY", CancellationToken.None);

            Assert.That(analogs, Has.Count.EqualTo(1));
            Assert.That(analogs[0].Event.Id, Is.EqualTo("observed"));
            Assert.That(analogs[0].Context.Inflation, Is.EqualTo(2.5));
            Assert.That(analogs[0].Context.Regime, Is.EqualTo("easing"));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    private static (SqliteHistoricalStore Store, string Path) CreateStore()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        return (new SqliteHistoricalStore("Data Source=" + path), path);
    }

    private static HistoricalEvent Event(string id, string category, DateTimeOffset firstKnownAt) =>
        new(
            id,
            category,
            "US",
            firstKnownAt.AddDays(-1),
            firstKnownAt,
            0.7,
            null,
            "https://example.org/source",
            "Historical event");
}
