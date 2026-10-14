using System;
using AlgoTrader.Persistence;
using AlgoTrader.Application;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using Microsoft.EntityFrameworkCore;

namespace AlgoTrader.Host;

internal static class HostApplicationInitializer
{
    public static async Task InitializeAsync(WebApplication app)
    {
        var services = app.Services;
        _ = services.GetRequiredService<AgentModuleCatalog>();

        var documentQuota = services.GetRequiredService<MonthlyDocumentQuota>();
        await documentQuota.InitializeAsync(CancellationToken.None);

        await InitializeTradingDatabaseAsync(services);
        var riskOptions = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(services.GetRequiredService<SpecialistDatabaseOptions>().Connection(PersistenceDomain.Risk)).Options;
        await using (var riskDatabase = new TradingDbContext(riskOptions))
        {
            await DatabaseBootstrap.InitializeAsync(riskDatabase, CancellationToken.None);
        }
        await services.GetRequiredService<ISpecialistPersistenceProvider>().InitializeAsync(CancellationToken.None);
        await LegacyMarketHistoryTransfer.CopyAsync(
            "Data Source=" + Path.Combine(Path.GetDirectoryName(Path.GetFullPath(services.GetRequiredService<ResearchOptions>().DatabasePath))!, "algtrader-industrial.db"),
            services.GetRequiredService<SpecialistDatabaseOptions>().Connection(PersistenceDomain.Risk), CancellationToken.None);
        var catalogStore = services.GetRequiredService<IInstrumentCatalogStore>();
        await catalogStore.InitializeAsync(CancellationToken.None);
        await catalogStore.SaveAsync(services.GetRequiredService<InstrumentCatalogSnapshot>(), CancellationToken.None);
        await services.GetRequiredService<ITradingCalendarStore>().InitializeAsync(CancellationToken.None);

        var dataHubConnection = services.GetRequiredService<DataHubConnection>();
        var predictionStore = services.GetRequiredService<IPredictionStore>();

        await predictionStore.InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<AlgoTrader.Trading.IStrategyConfigurationStore>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<AlgoTrader.Trading.IPositionStateStore>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<ITrainingDatasetStore>().InitializeAsync(CancellationToken.None);

        var dataHub = services.GetRequiredService<ExternalDataHub>();
        var databases = services.GetRequiredService<SpecialistDatabaseOptions>();
        foreach (var domain in new[] { PersistenceDomain.Macro, PersistenceDomain.News, PersistenceDomain.Equity })
        {
            var connection = databases.Connection(domain);
            if (domain is PersistenceDomain.Macro or PersistenceDomain.News)
            {
                await dataHub.InitializeAsync(connection, CancellationToken.None);
            }
            var adapter = new HistoricalDocumentAdapters(services.GetRequiredService<IHttpClientFactory>().CreateClient("data-hub"), connection,
                services.GetRequiredService<ILogger<HistoricalDocumentAdapters>>(), services.GetRequiredService<DocumentTextStorageOptions>(), domain == PersistenceDomain.News);
            await adapter.InitializeAsync(CancellationToken.None);
            await new ResearchArchive(connection).InitializeAsync(CancellationToken.None);
        }

        var platformAdapter = new HistoricalDocumentAdapters(services.GetRequiredService<IHttpClientFactory>().CreateClient("data-hub"),
            dataHubConnection.Value, services.GetRequiredService<ILogger<HistoricalDocumentAdapters>>(),
            services.GetRequiredService<DocumentTextStorageOptions>(), false);
        await platformAdapter.InitializeAsync(CancellationToken.None);
        await new ResearchArchive(dataHubConnection.Value).InitializeAsync(CancellationToken.None);
        var platformCatalog = new SqliteInstrumentCatalogStore(dataHubConnection.Value);
        await platformCatalog.InitializeAsync(CancellationToken.None);
        await platformCatalog.SaveAsync(services.GetRequiredService<InstrumentCatalogSnapshot>(), CancellationToken.None);

        var documentAdapters = services.GetRequiredService<HistoricalDocumentAdapters>();
        await documentAdapters.InitializeAsync(CancellationToken.None);
        await HistoricalDocumentIntegritySchema.InitializeAsync(
            databases.Connection(PersistenceDomain.News),
            CancellationToken.None);

        var researchArchive = services.GetRequiredService<IResearchArchive>();
        await researchArchive.InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IEventEvidenceStore>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IAgentContractStore>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IAggregationStore>().InitializeAsync(CancellationToken.None);

    }

    private static async Task InitializeTradingDatabaseAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();

        var contextFactory = scope.ServiceProvider
            .GetRequiredService<IDbContextFactory<TradingDbContext>>();

        await using var database = await contextFactory.CreateDbContextAsync();

        await DatabaseBootstrap.InitializeAsync(database, CancellationToken.None);
        await database.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        await database.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=30000;");
    }
}

