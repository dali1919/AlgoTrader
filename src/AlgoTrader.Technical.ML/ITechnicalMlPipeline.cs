using AlgoTrader.MachineLearning;

namespace AlgoTrader.Technical.ML;

public interface ITechnicalMlPipeline
{
    Task<TechnicalMlPipelineResult> RunAsync(TechnicalMlCampaignRequest request, string newOutputDirectory,
        MlPromotionPolicy? promotionPolicy = null, CancellationToken cancellationToken = default);
}
