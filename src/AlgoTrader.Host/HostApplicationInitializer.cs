using System;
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
        var catalogStore = services.GetRequiredService<IInstrumentCatalogStore>();
        await catalogStore.InitializeAsync(CancellationToken.None);
        await catalogStore.SaveAsync(services.GetRequiredService<InstrumentCatalogSnapshot>(), CancellationToken.None);
        await services.GetRequiredService<ITradingCalendarStore>().InitializeAsync(CancellationToken.None);

        var dataHubConnection = services.GetRequiredService<DataHubConnection>();
        var predictionStore = services.GetRequiredService<PredictionSqliteStore>();

        await predictionStore.InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<ITrainingDatasetStore>().InitializeAsync(CancellationToken.None);

        var dataHub = services.GetRequiredService<ExternalDataHub>();
        await dataHub.InitializeAsync(dataHubConnection.Value, CancellationToken.None);

        var documentAdapters = services.GetRequiredService<HistoricalDocumentAdapters>();
        await documentAdapters.InitializeAsync(CancellationToken.None);
        await HistoricalDocumentIntegritySchema.InitializeAsync(
            dataHubConnection.Value,
            CancellationToken.None);

        var researchArchive = services.GetRequiredService<ResearchArchive>();
        await researchArchive.InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IEventEvidenceStore>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<IAgentContractStore>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<SqliteNewsModelCache>().InitializeAsync(CancellationToken.None);
        await services.GetRequiredService<SqliteRiskFeatureStore>().InitializeAsync(CancellationToken.None);
        await new SqliteCorporateReportStore(dataHubConnection.Value).InitializeAsync(CancellationToken.None);
        await new SqliteInputSnapshotStore(dataHubConnection.Value).InitializeAsync(CancellationToken.None);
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

