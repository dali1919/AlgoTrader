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
        services.AddSingleton(new SqliteNewsModelCache(connectionString));
        services.AddSingleton(new SqliteRiskFeatureStore(connectionString));
        services.AddSingleton<VerifiedNewsAgent>();
        services.AddSingleton<VerifiedRiskAgent>();
        services.AddSingleton<INewsAgent>(provider => provider.GetRequiredService<VerifiedNewsAgent>());
        services.AddSingleton<IRiskAgent>(provider => provider.GetRequiredService<VerifiedRiskAgent>());
        return services;
    }
}
