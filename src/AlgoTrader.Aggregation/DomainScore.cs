namespace AlgoTrader.Aggregation;

public sealed record DomainScore(string Agent, double? Score, double ObservedContribution,
    double Coverage, double? SignedPressure, string Status, string[] Reasons);
