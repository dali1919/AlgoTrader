namespace AlgoTrader.Domain;

public sealed record AnalysisMetric(string Name, double? Value, string Unit, string Method);
