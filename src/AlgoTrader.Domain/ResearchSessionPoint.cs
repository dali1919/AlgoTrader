namespace AlgoTrader.Domain;

/// <summary>Historical reconstructed decision time, not a claim of provider publication availability.</summary>
public sealed record ResearchSessionPoint(DateOnly Session, DateTimeOffset DecisionAtUtc, double GrossWealth);
