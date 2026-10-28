using AlgoTrader.Technical.ML;

namespace AlgoTrader.HostV6;

public sealed record NativeTechnicalPrediction(string RequestId, string RequestSha256, string ModelArtifactId,
    DateTimeOffset RecordedAt, NativeTechnicalPredictionRequest Request, string ModelTrainingTemporalMode,
    NativeTechnicalInput Input, TechnicalFeatureFrame Features,
    TechnicalTrendForecast Forecast, string Usage = "ResearchOnly");
