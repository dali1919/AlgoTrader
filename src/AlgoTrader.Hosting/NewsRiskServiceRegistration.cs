using AlgoTrader.News;
using AlgoTrader.Risk;
using AlgoTrader.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AlgoTrader.Host;

public static class NewsRiskServiceRegistration
{
    public static IServiceCollection AddNewsRiskAgents(this IServiceCollection services, string connectionString, IConfiguration configuration)
    {
        services.AddSingleton(configuration.GetSection("Agents:News:Options").Get<NewsAgentOptions>() ?? new());
        services.AddSingleton(configuration.GetSection("Agents:Risk:Options").Get<RiskCalculationOptions>() ?? new());
        services.TryAddSingleton<INewsEvidenceModel, OfflineNewsEvidenceModel>();
        services.AddSingleton<AlgoTrader.Persistence.News.NewsPersistence>();
        services.AddSingleton<AlgoTrader.Persistence.Risk.RiskPersistence>();
        services.AddSingleton(provider =>
        {
            var persistence = provider.GetRequiredService<AlgoTrader.Persistence.News.NewsPersistence>();
            var storage = provider.GetRequiredService<AlgoTrader.Persistence.ISpecialistPersistenceProvider>();
            return new VerifiedNewsAgent(persistence.Sources, persistence.Snapshots, persistence.Results,
                provider.GetRequiredService<INewsEvidenceModel>(), provider.GetRequiredService<AlgoTrader.Application.IMonthlyDocumentQuota>(),
                storage.Resolve<AlgoTrader.Persistence.News.INewsModelCache>(AlgoTrader.Persistence.PersistenceDomain.News),
                provider.GetRequiredService<NewsAgentOptions>());
        });
        services.AddSingleton(provider =>
        {
            var persistence = provider.GetRequiredService<AlgoTrader.Persistence.Risk.RiskPersistence>();
            var storage = provider.GetRequiredService<AlgoTrader.Persistence.ISpecialistPersistenceProvider>();
            return new VerifiedRiskAgent(persistence.Sources, persistence.Snapshots, persistence.Results,
                provider.GetRequiredService<RiskCalculationOptions>(),
                storage.Resolve<AlgoTrader.Persistence.Risk.IRiskFeatureStore>(AlgoTrader.Persistence.PersistenceDomain.Risk));
        });
        services.AddSingleton<INewsAgent>(provider => provider.GetRequiredService<VerifiedNewsAgent>());
        services.AddSingleton<IRiskAgent>(provider => provider.GetRequiredService<VerifiedRiskAgent>());
        return services;
    }
}
