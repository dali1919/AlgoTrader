using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.Technical.ML;

public static class TechnicalMlServices
{
    public static IServiceCollection AddTechnicalMachineLearning(this IServiceCollection services)
    {
        services.AddSingleton<TechnicalMlTrainer>();
        services.AddSingleton<ITechnicalMlPredictor, TechnicalMlPredictor>();
        services.AddSingleton<TechnicalMlAnalysisService>();
        services.AddSingleton<TechnicalTrendTrainer>();
        services.AddSingleton<ITechnicalTrendPredictor, TechnicalTrendPredictor>();
        services.AddSingleton<TechnicalTrendAnalysisService>();
        services.AddTransient<TechnicalMlPipeline>();
        services.AddTransient<ITechnicalMlPipeline, TechnicalMlPipeline>();
        return services;
    }

    public static IServiceCollection AddTechnicalMlWorker<TSource>(this IServiceCollection services, TechnicalMlWorkerOptions? options = null)
        where TSource : class, ITechnicalMlJobSource
    {
        var settings = options ?? new();
        settings.Validate();
        services.AddSingleton(settings);
        services.AddSingleton<ITechnicalMlJobSource, TSource>();
        services.AddHostedService<TechnicalMlWorker>();
        return services;
    }
}
