namespace AlgoTrader.HistoricalIntelligence;

public sealed record HistoricalBar(
    string Symbol,
    DateTimeOffset Timestamp,
    double Close,
    string Provider = "Unknown");
