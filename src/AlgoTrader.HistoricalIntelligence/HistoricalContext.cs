namespace AlgoTrader.HistoricalIntelligence;

public sealed record HistoricalContext(
    string EventId,
    double? Inflation,
    double? PolicyRate,
    double? Volatility,
    double? ExpectedProbability,
    string? Regime);
