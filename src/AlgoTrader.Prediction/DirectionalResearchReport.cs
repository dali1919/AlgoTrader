using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

public sealed record DirectionalResearchReport(string Id, DirectionalResearchProtocol Protocol,
    string[] DatasetIds, DirectionalResearchModel[] Models, DirectionalResearchPrediction[] Predictions,
    DirectionalResearchMetrics Metrics, Dictionary<string, DirectionalResearchMetrics> ByAsset,
    Dictionary<string, DirectionalResearchMetrics> ByYear, string[] SkippedFolds,
    DirectionalResearchModel LatestModel, DirectionalResearchPrediction[] LatestForecasts,
    string TemporalMode = "HistoricalReconstruction", string PredictiveValidation = "NotEstablished");
