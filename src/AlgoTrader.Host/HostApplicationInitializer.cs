using System;
using AlgoTrader.Application;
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

        var documentQuota = services.GetRequiredService<MonthlyDocumentQuota>();
        await documentQuota.InitializeAsync(CancellationToken.None);

        await InitializeTradingDatabaseAsync(services);

        var dataHubConnection = services.GetRequiredService<DataHubConnection>();
        var predictionStore = services.GetRequiredService<PredictionSqliteStore>();

        await predictionStore.InitializeAsync(CancellationToken.None);

        var dataHub = services.GetRequiredService<ExternalDataHub>();
        await dataHub.InitializeAsync(dataHubConnection.Value, CancellationToken.None);

        var documentAdapters = services.GetRequiredService<HistoricalDocumentAdapters>();
        await documentAdapters.InitializeAsync(CancellationToken.None);
        await HistoricalDocumentIntegritySchema.InitializeAsync(
            dataHubConnection.Value,
            CancellationToken.None);

        var researchArchive = services.GetRequiredService<ResearchArchive>();
        await researchArchive.InitializeAsync(CancellationToken.None);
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
