using AlgoTrader.Prediction;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AlgoTrader.HostV6;

public static class StaticTechnicalServiceCollectionExtensions
{
    public static IServiceCollection AddStaticTechnicalScoring(this IServiceCollection services,
        StaticTechnicalConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton<IStaticTechnicalWeightProvider>(new ConfiguredStaticTechnicalWeightProvider(configuration));
        services.TryAddSingleton<StaticTechnicalScoringService>();
        return services;
    }
}
