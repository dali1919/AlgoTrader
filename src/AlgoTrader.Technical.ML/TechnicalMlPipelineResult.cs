using AlgoTrader.MachineLearning;

namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlPipelineResult(string Status, string? CandidateId, string? CurrentId,
    int FeaturesStored, MlPromotionDecision? Decision, string PredictiveValidation = "NotEstablished");
