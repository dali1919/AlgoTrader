namespace AlgoTrader.Aggregation;

public sealed record ParameterScoringRule(string Agent, string Metric, string Unit, double Reference,
    double Scale, double Weight = 1, double PressureDirection = 1, string? ProbabilityMetric = null);
