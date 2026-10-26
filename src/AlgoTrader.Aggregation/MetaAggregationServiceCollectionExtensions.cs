using AlgoTrader.MachineLearning;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AlgoTrader.Aggregation;

public static class MetaAggregationServiceCollectionExtensions
{
    public static IServiceCollection AddLightGbmMetaAggregation(this IServiceCollection services,
        MetaAggregationOptions options, Func<string, IMlResearchStore> stores)
    {
        options.Validate();
        services.AddSingleton(options);
        services.AddSingleton(new MetaAggregationStoreFactory(stores));
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<MetaAggregationRunner>();
        return services;
    }
}
