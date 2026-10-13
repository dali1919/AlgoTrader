using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class InstrumentCatalogPersistenceTests
{
    [Test]
    public async Task SaveAsync_ReplayRestartAndNewSnapshotPreserveHistoricalIdentity()
    {
        await using var database = SqliteTestDatabase.Create(nameof(InstrumentCatalogPersistenceTests));
        var store = new SqliteInstrumentCatalogStore(database.ConnectionString);
        var initial = Snapshot();
        await store.InitializeAsync(CancellationToken.None);

        await store.SaveAsync(initial, CancellationToken.None);
        await store.SaveAsync(initial, CancellationToken.None);
        var revised = initial with { Id = "catalog-2", ProviderMappings = [initial.ProviderMappings[0] with { ProviderSymbol = "RENAMED" }] };
        await store.SaveAsync(revised, CancellationToken.None);
        var restarted = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await restarted.InitializeAsync(CancellationToken.None);
        var original = await restarted.GetAsync(initial.Id, CancellationToken.None);
        var latest = await restarted.GetAsync(revised.Id, CancellationToken.None);

        Assert.That(original, Is.Not.Null);
        Assert.That(latest, Is.Not.Null);
        Assert.That(InstrumentCatalog.Resolve(original!, "INDEX", "Provider", new(2025, 1, 1)).ProviderSymbol, Is.EqualTo("ETF"));
        Assert.That(InstrumentCatalog.Resolve(latest!, "INDEX", "Provider", new(2025, 1, 1)).ProviderSymbol, Is.EqualTo("RENAMED"));
        Assert.That(await restarted.GetAsync("missing", CancellationToken.None), Is.Null);
        await using var db = await database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM instrument_catalog_versions;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(2));
        command.CommandText = "SELECT COUNT(*) FROM catalog_provider_mappings;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(2));
    }

    [Test]
    public async Task SaveAsync_ConflictingVersionIdRejectsMutationAndKeepsStoredEvidence()
    {
        await using var database = SqliteTestDatabase.Create(nameof(InstrumentCatalogPersistenceTests));
        var store = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var snapshot = Snapshot();
        await store.SaveAsync(snapshot, CancellationToken.None);

        Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(snapshot with
        {
            ProviderMappings = [snapshot.ProviderMappings[0] with { ProviderSymbol = "WRONG" }]
        }, CancellationToken.None));
        var persisted = await store.GetAsync(snapshot.Id, CancellationToken.None);

        Assert.That(persisted!.ProviderMappings[0].ProviderSymbol, Is.EqualTo("ETF"));
    }

    [Test]
    public async Task SaveAsync_InvalidRelationAndCancellationDoNotPartiallyPersistCatalog()
    {
        await using var database = SqliteTestDatabase.Create(nameof(InstrumentCatalogPersistenceTests));
        var store = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var snapshot = Snapshot();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(snapshot with
        {
            ProviderMappings = [snapshot.ProviderMappings[0] with { InstrumentId = "missing" }]
        }, CancellationToken.None));
        Assert.CatchAsync<OperationCanceledException>(() => store.SaveAsync(snapshot, cancellation.Token));

        Assert.That(await store.GetAsync(snapshot.Id, CancellationToken.None), Is.Null);
    }

    private static InstrumentCatalogSnapshot Snapshot() => new("catalog-1",
        [new("instrument-1", "ETF", "Observed ETF", "USD", "US_LISTED", "UTC", "ETF", "US_ETF")],
        [new("INDEX", "Research index")], [new("instrument-1", "Provider", "ETF", new(2020, 1, 1))],
        [new("INDEX", "instrument-1", true, "Research approximation", new(2020, 1, 1))],
        [new("default", "INDEX", new(2020, 1, 1))]);
}
