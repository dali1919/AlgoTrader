namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendHorizonForecast(string Horizon, int HorizonSessions, string TargetId,
    string TargetKind, string? BenchmarkSymbol, double AssetCostBps, double BenchmarkCostBps, string ModelId, double[] Boundaries, string BoundaryRule,
    DateTimeOffset ModelKnowledgeThrough, Dictionary<string, double> Probabilities,
    string PredictionMode = "Calibrated", string SelectionReason = "LegacyIndependentCalibration");

