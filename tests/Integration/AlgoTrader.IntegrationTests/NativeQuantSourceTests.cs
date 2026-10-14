using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class NativeQuantSourceTests
{
    [Test]
    public async Task SaveAsync_MacroCorrection_PreservesFirstObservationAndVerifiesSnapshotCutoffs()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NativeQuantSourceTests));
        var observed = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var published = observed.AddYears(-1);
        var store = new SqliteMacroSourceStore(database.ConnectionString, new EvidenceTestClock(observed));
        await store.InitializeAsync(CancellationToken.None);

        await store.SaveAsync("GDP", new(2024, 10, 1), 100, published, "ALFRED-vintage", CancellationToken.None);
        await store.SaveAsync("GDP", new(2024, 10, 1), 100, published, "ALFRED-vintage", CancellationToken.None);
        await store.SaveAsync("GDP", new(2024, 10, 1), 101, published.AddDays(1), "ALFRED-vintage", CancellationToken.None);
        var rows = await store.ReadVintagesAsync("GDP", observed, "StrictObservedAsOf", CancellationToken.None);

        Assert.That(rows.Select(row => row.Value), Is.EqualTo(new[] { 100d, 101d }));
        Assert.That(await store.ReadVintagesAsync("GDP", observed.AddTicks(-1), "StrictObservedAsOf", CancellationToken.None), Is.Empty);
        Assert.That(await store.ReadVintagesAsync("GDP", published, "HistoricalReconstruction", CancellationToken.None), Has.Length.EqualTo(1));
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);
        var first = rows[0];
        var reference = new AnalysisDataReference("macro", first.VersionId, ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(first)), first.AvailableAtUtc);
        var context = new AnalysisContext("macro-input", observed, 5, "days", "StrictObservedAsOf", "native-source-v1", ["GDP"], [reference], "test-v1", new string('A', 64));
        Assert.That((await snapshots.FreezeAsync(context, CancellationToken.None)).Context.Inputs.Single(), Is.EqualTo(reference));
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "future", AsOfUtc = observed.AddTicks(-1) }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "wrong-series", Scope = ["CPI"] }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync("GDP", new(2024, 10, 1), double.NaN, published, "ALFRED-vintage", CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => store.ReadVintagesAsync("GDP", observed, "unknown", CancellationToken.None));
    }

    [Test]
    public async Task ReadObservationsAsync_ProviderCorrections_PreservesExactVersionsAndObservationBoundary()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NativeQuantSourceTests));
        await using var trading = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options);
        await DatabaseBootstrap.InitializeAsync(trading, CancellationToken.None);
        var at = new DateTimeOffset(2025, 1, 1, 23, 0, 0, TimeSpan.Zero);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var original = new MarketBarInput("SPY", at, 100, 105, 95, 100, 1000, "Provider");
        await repository.UpsertAsync([original], CancellationToken.None);
        var first = (await repository.ReadRevisionsAsync("SPY", DateTimeOffset.UtcNow, CancellationToken.None)).Single();
        await repository.UpsertAsync([original with { Close = 101 }], CancellationToken.None);
        var reader = new SqliteMarketObservationReader(database.ConnectionString);

        var all = await reader.ReadObservationsAsync("SPY", at, DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);

        Assert.That(all.Select(row => row.Close), Is.EqualTo(new[] { 100d, 101d }));
        Assert.That(all[0].VersionId, Is.EqualTo(first.Id));
        Assert.That(await reader.ReadObservationsAsync("SPY", at, first.CapturedAt.AddTicks(-1), "StrictObservedAsOf", CancellationToken.None), Is.Empty);
        Assert.That(await reader.ReadObservationsAsync("SPY", at, at, "HistoricalReconstruction", CancellationToken.None), Has.Length.EqualTo(2));
        Assert.ThrowsAsync<ArgumentException>(() => reader.ReadObservationsAsync("SPY", at, at, "unknown", CancellationToken.None));
    }
    [Test]
    public async Task FreezeAsync_MarketCatalogMapping_MatchesProviderInstrumentAndRejectsInventedProviderSymbol()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NativeQuantSourceTests));
        await using var trading = new TradingDbContext(new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(database.ConnectionString).Options);
        await DatabaseBootstrap.InitializeAsync(trading, CancellationToken.None);
        var at = new DateTimeOffset(2025, 1, 1, 23, 0, 0, TimeSpan.Zero);
        var catalog = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await catalog.InitializeAsync(CancellationToken.None);
        await catalog.SaveAsync(new("market-catalog", [new("spy-instrument", "SPY", "SPY fund", "USD", "US", "UTC", "ETF", "US_ETF")],
            [new("SPY", "SPY research asset")], [new("spy-instrument", "Provider", "SPY", new(2020, 1, 1))],
            [new("SPY", "spy-instrument", false, null, new(2020, 1, 1))], [new("default", "SPY", new(2020, 1, 1))]), CancellationToken.None);
        var repository = new AdoMarketBarRepository(database.ConnectionString, NullLogger<AdoMarketBarRepository>.Instance);
        var original = new MarketBarInput("SPY", at, 100, 105, 95, 100, 1000, "Provider", "spy-instrument", "SPY", "market-catalog", "Raw");
        await repository.UpsertAsync([original], CancellationToken.None);
        await repository.UpsertAsync([original with { SourceProviderSymbol = "INVENTED" }], CancellationToken.None);
        var rows = await new SqliteMarketObservationReader(database.ConnectionString).ReadObservationsAsync("SPY", at, DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);
        var reference = new AnalysisDataReference("market", rows[0].VersionId, rows[0].ContentHash, rows[0].AvailableAtUtc);
        var context = new AnalysisContext("market-input", DateTimeOffset.UtcNow, 5, "days", "StrictObservedAsOf", "native-source-v1", ["SPY"], [reference], "test-v1", new string('A', 64));

        Assert.That((await snapshots.FreezeAsync(context, CancellationToken.None)).Context.Inputs.Single(), Is.EqualTo(reference));
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "bad-market-proof",
            Inputs = [reference with { VersionId = rows[1].VersionId, ContentHash = rows[1].ContentHash }] }, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(context with { RequestKey = "wrong-market-hash",
            Inputs = [reference with { ContentHash = new string('B', 64) }] }, CancellationToken.None));
    }
    [Test]
    public async Task SaveAsync_ConservativeVintageEmbargo_PreservesObservedSourceButHidesItUntilAvailability()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NativeQuantSourceTests));
        var observed = DateTimeOffset.UtcNow;
        var available = observed.AddDays(1);
        var store = new SqliteMacroSourceStore(database.ConnectionString, new EvidenceTestClock(observed));
        await store.InitializeAsync(CancellationToken.None);

        await store.SaveAsync("GDP", new(2024, 1, 1), 100, available, "ALFRED-vintage", CancellationToken.None);

        Assert.That(await store.ReadVintagesAsync("GDP", available.AddTicks(-1), "HistoricalReconstruction", CancellationToken.None), Is.Empty);
        var row = (await store.ReadVintagesAsync("GDP", available, "StrictObservedAsOf", CancellationToken.None)).Single();
        Assert.That(row.RecordedAtUtc, Is.EqualTo(observed));
        Assert.That(row.AvailableAtUtc, Is.EqualTo(available));
    }
}
