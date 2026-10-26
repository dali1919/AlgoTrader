namespace AlgoTrader.Fundamental.Research;

public sealed record LearnedFusionObservation(string Symbol, DateTimeOffset DecisionAt, string Horizon,
    int HorizonSessions, string Fold, string Cohort, string TargetId, int Class,
    double[] Technical, double[] Fundamental, double[] Grid, double[] Learned,
    double[]? LearnedRaw, string Mode, string? LearnedModelId, string? FallbackReason);
