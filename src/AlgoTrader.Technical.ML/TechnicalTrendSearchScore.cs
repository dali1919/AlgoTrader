namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendSearchScore(string Id, int WindowYears, float L2, string FeatureSet,
    int CompletedFolds, double? LogLoss, double? Brier, string? SkipReason);
