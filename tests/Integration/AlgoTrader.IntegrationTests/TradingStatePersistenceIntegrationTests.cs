using AlgoTrader.Testing;
using AlgoTrader.Trading;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class TradingStatePersistenceIntegrationTests
{
    [Test]
    public async Task StrategyConfigurationStore_RoundTripsUpdatesAndListsPersistedSettings()
    {
        await using var database = SqliteTestDatabase.Create();
        var store = new StrategyConfigurationStore($"Data Source={database.DatabasePath}");
        await store.InitializeAsync();
        var original = new StrategyEngineSettings(new[] { new StrategyAllocation("momentum", 0.6), new StrategyAllocation("sma", 0.4) }, 0.7, 0.9);

        await store.SaveAsync("portfolio_main", original);
        var loaded = await store.LoadAsync("portfolio_main");
        Assert.That(loaded, Is.Not.Null);
        Assert.That(loaded!.Settings.Allocations, Is.EqualTo(original.Allocations));
        Assert.That(loaded.Settings.MaxAssetWeight, Is.EqualTo(original.MaxAssetWeight));
        Assert.That(loaded.Settings.MaxGrossExposure, Is.EqualTo(original.MaxGrossExposure));
        Assert.That(await store.ListAsync(), Is.EqualTo(new[] { "portfolio_main" }));

        var updated = new StrategyEngineSettings(new[] { new StrategyAllocation("momentum", 0.25) }, 0.5, 0.5);
        await store.SaveAsync("portfolio_main", updated);
        var reread = await store.LoadAsync("portfolio_main");

        Assert.That(reread!.Settings.Allocations, Is.EqualTo(updated.Allocations));
        Assert.That(reread.Settings.MaxAssetWeight, Is.EqualTo(updated.MaxAssetWeight));
        Assert.That(reread.Settings.MaxGrossExposure, Is.EqualTo(updated.MaxGrossExposure));
        Assert.That(await store.ListAsync(), Is.EqualTo(new[] { "portfolio_main" }));
        Assert.That(await store.LoadAsync("missing"), Is.Null);
    }

    [Test]
    public async Task StrategyConfigurationStore_RejectsInvalidIdsAndNonfiniteOrOverallocatedWeights()
    {
        await using var database = SqliteTestDatabase.Create();
        var store = new StrategyConfigurationStore($"Data Source={database.DatabasePath}");
        await store.InitializeAsync();

        Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync("../bad", new StrategyEngineSettings(Array.Empty<StrategyAllocation>())));
        Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync("nan", new StrategyEngineSettings(new[] { new StrategyAllocation("momentum", double.NaN) })));
        Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync("over", new StrategyEngineSettings(new[]
        {
            new StrategyAllocation("momentum", 0.8),
            new StrategyAllocation("sma", 0.4)
        })));
    }

    [Test]
    public async Task PositionStateStore_PersistsChronologicalTransitionsAndRejectsStaleWrites()
    {
        await using var database = SqliteTestDatabase.Create();
        var store = new PositionStateStore($"Data Source={database.DatabasePath}");
        await store.InitializeAsync();
        var first = new PositionState("SPY", PositionPhase.Defensive, 0, new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var next = new PositionState("SPY", PositionPhase.Reentry, 0.25, first.UpdatedAt.AddDays(1));

        Assert.That(await store.LoadAsync("core", "SPY"), Is.Null);
        await store.SaveAsync("core", first);
        await store.SaveAsync("core", next);
        Assert.That(await store.LoadAsync("core", "SPY"), Is.EqualTo(next));
        Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync("core", first));
        Assert.That(await store.LoadAsync("core", "SPY"), Is.EqualTo(next));
        Assert.That(await store.LoadAsync("satellite", "SPY"), Is.Null);
    }
}
