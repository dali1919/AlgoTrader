namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendCampaignRequest(string DatasetVersion, TechnicalMlSeries[] Series,
    TechnicalTrendProtocol[] Horizons, TechnicalMlFold[] Folds, DateTimeOffset EvaluationCutoff, TechnicalMlSeries? Benchmark = null,
    TechnicalMlAlgorithm[]? Algorithms = null, TechnicalMlAlgorithm ForecastAlgorithm = TechnicalMlAlgorithm.LightGbm, string? ForecastFoldId = null,
    TechnicalMlSeries[]? EvaluationSeries = null);

