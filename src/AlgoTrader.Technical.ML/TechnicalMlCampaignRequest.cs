namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlCampaignRequest(string DatasetVersion, TechnicalMlSeries[] Series,
    TechnicalMlProtocol Protocol, TechnicalMlFold[] Folds, DateTimeOffset EvaluationCutoff, TechnicalMlSeries? Benchmark = null);
