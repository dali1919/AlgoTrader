using AlgoTrader.Persistence;
using AlgoTrader.Application;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;

namespace AlgoTrader.Host;

internal static class HostApplicationInitializer
{
    public static async Task InitializeAsync(WebApplication app)
    {
        var services = app.Services;
        _ = services.GetRequiredService<AgentModuleCatalog>();

        await services.GetRequiredService<ISpecialistPersistenceProvider>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<AlgoTrader.Trading.ITradingStoreInitializer>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IRepository>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IMonthlyDocumentQuota>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IHistoricalStore>().InitializeAsync(CancellationToken.None);
        var catalogStore = services.GetRequiredService<IInstrumentCatalogStore>();
        await catalogStore.InitializeAsync(CancellationToken.None);
        await catalogStore.SaveAsync(services.GetRequiredService<InstrumentCatalogSnapshot>(), CancellationToken.None);
        await services.GetRequiredService<ITradingCalendarStore>().InitializeAsync(CancellationToken.None);

        var predictionStore = services.GetRequiredService<IPredictionStore>();

        await predictionStore.InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<AlgoTrader.Trading.IStrategyConfigurationStore>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<AlgoTrader.Trading.IPositionStateStore>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<ITrainingDatasetStore>().InitializeAsync(CancellationToken.None);

        var dataHub = services.GetRequiredService<ExternalDataHub>();
        await dataHub.InitializeAsync(CancellationToken.None);
        // News is the primary, unkeyed workflow scope; both keyed and unkeyed replacements are supported.
        await services.GetRequiredService<IDocumentCollectionStore>().InitializeAsync(CancellationToken.None);
        foreach (var domain in new[] { PersistenceDomain.Macro, PersistenceDomain.Equity, PersistenceDomain.Risk })
        {
            await services.GetRequiredKeyedService<IDocumentCollectionStore>(domain).InitializeAsync(CancellationToken.None);
            await services.GetRequiredKeyedService<IResearchArchive>(domain).InitializeAsync(CancellationToken.None);
        }

        await services.GetRequiredService<ISecReportPersistence>().InitializeAsync(CancellationToken.None);

        var researchArchive = services.GetRequiredService<IResearchArchive>();
        await researchArchive.InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IEventEvidenceStore>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IAgentContractStore>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IAggregationStore>().InitializeAsync(CancellationToken.None);
    }
}
