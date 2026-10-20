using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.Technical.ML;

public static class TechnicalMlServices
{
    public static IServiceCollection AddTechnicalMachineLearning(this IServiceCollection services)
    {
        services.AddSingleton<TechnicalMlTrainer>();
        services.AddSingleton<ITechnicalMlPredictor, TechnicalMlPredictor>();
        return services;
    }
}
