using AlgoTrader.Application;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Host;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;
using AlgoTrader.Persistence;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class SelectedRiskPersistenceTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task UpsertAsync_SelectedRiskOwner_CatalogCalendarExactSourcesAndSnapshotSurviveRestart(bool replaceProvider)
    {
        await using var database = SqliteTestDatabase.Create($"RiskRoot/{Guid.NewGuid():N}");
        await using var selected = SqliteTestDatabase.Create($"SelectedRisk/{Guid.NewGuid():N}");
        var selectedOptions = SpecialistDatabaseOptions.Create(Path.GetDirectoryName(selected.DatabasePath)!);
        var at = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(-1).AddHours(12), TimeSpan.Zero);
        AnalysisContext? context = null;
        for (var restart = 0; restart < 2; restart++)
        {
            var builder = WebApplication.CreateBuilder();
            builder.Configuration["Research:DatabasePath"] = database.DatabasePath;
            if (replaceProvider)
            {
                builder.Services.AddSingleton<ISpecialistPersistenceProvider>(new SqliteSpecialistPersistenceProvider(selectedOptions));
            }
            await HostServiceRegistration.RegisterAsync(builder);
            await using var app = builder.Build();
            await HostApplicationInitializer.InitializeAsync(app);
            var persistence = app.Services.GetRequiredService<ISpecialistPersistenceProvider>();
            var catalog = app.Services.GetRequiredService<InstrumentCatalogSnapshot>();
            Assert.That((await persistence.Resolve<IInstrumentCatalogStore>(PersistenceDomain.Risk).GetAsync(catalog.Id, CancellationToken.None))?.Id, Is.EqualTo(catalog.Id));
            var day = DateOnly.FromDateTime(at.UtcDateTime);
            var calendar = new TradingCalendarSnapshot("selected-risk-calendar", "REVIEW", "UTC", "fixture", day, day, [new(day, at, at.AddHours(1))]);
            await app.Services.GetRequiredService<ITradingCalendarStore>().SaveAsync(calendar, CancellationToken.None);
            Assert.That((await persistence.Resolve<ITradingCalendarStore>(PersistenceDomain.Risk).GetCoveringAsync("REVIEW", day, day, CancellationToken.None))!.Id, Is.EqualTo(calendar.Id));
            var asset = app.Services.GetRequiredService<IReadOnlyList<MarketDataAsset>>().First();
            var provider = asset.ProviderSymbols.Keys.First();
            var mapping = InstrumentCatalog.Resolve(catalog, asset.Id, provider, day);
            var market = app.Services.GetRequiredService<IMarketBarRepository>();
            if (restart == 0)
            {
                await market.UpsertAsync([new(asset.Id, at, 100, 105, 95, 100, 1000, provider,
                    mapping.Instrument.Id, mapping.ProviderSymbol, catalog.Id)], CancellationToken.None);
            }

            var rows = await app.Services.GetRequiredService<IMarketObservationReader>().ReadObservationsAsync(asset.Id, at.AddDays(-1), DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);

            Assert.That(rows, Has.Length.EqualTo(1));
            Assert.That((await app.Services.GetRequiredService<INativeSourceVersionReader>().GetMarketAsync(rows[0].VersionId, CancellationToken.None)).ContentHash, Is.EqualTo(rows[0].ContentHash));
            Assert.That(await market.ReadRevisionsAsync(asset.Id, DateTimeOffset.UtcNow, CancellationToken.None), Has.Length.EqualTo(1));
            context ??= new("selected-market-snapshot", DateTimeOffset.UtcNow, 5, "days", "StrictObservedAsOf", "native-source-v1",
                [asset.Id], [NativeSourceEnvelopeFactory.Create(rows[0]).Reference], "test-v1", new string('A', 64));
            var snapshots = app.Services.GetRequiredService<IInputSnapshotStore>();
            Assert.That((await snapshots.FreezeAsync(context, CancellationToken.None)).Context.Inputs, Is.EqualTo(context.Inputs));
            Assert.That(app.Services.GetRequiredService<AlgoTrader.Persistence.Risk.RiskPersistence>().Snapshots, Is.SameAs(snapshots));
            Assert.CatchAsync<OperationCanceledException>(() => market.UpsertAsync([], new CancellationToken(true)));
            if (replaceProvider)
            {
                var fallback = app.Services.GetRequiredService<SpecialistDatabaseOptions>().Paths[PersistenceDomain.Risk];
                Assert.That(File.Exists(fallback), Is.False, "Selected Risk operations must not create the fallback database.");
            }
        }
    }
}
