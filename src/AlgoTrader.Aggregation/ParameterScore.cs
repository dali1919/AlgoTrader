namespace AlgoTrader.Aggregation;

public sealed record ParameterScore(string Agent, string Metric, string Unit, double? Value,
    double? Amplitude, double? Change, double? TrendShift, double? EventProbability,
    double? Score, double? SignedPressure, string[] ResultIds, string[] Reasons);
