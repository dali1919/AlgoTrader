namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendObservation(string Symbol, DateTimeOffset AsOf, DateTimeOffset LabelEndAt,
    int Class, double[] Probabilities, double[] ReferenceProbabilities, string Horizon, int HorizonSessions,
    string TargetId, string ModelId, string Fold, string Algorithm, string Cohort, DateTimeOffset ModelKnowledgeThrough,
    double[]? RawProbabilities = null, double[]? CalibratedProbabilities = null, string? PredictionMode = null,
    string CalibrationStatus = "Legacy");
