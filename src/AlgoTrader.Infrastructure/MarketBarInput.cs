namespace AlgoTrader.Infrastructure;

public sealed record MarketBarInput(
    string Symbol,
    DateTimeOffset TimestampUtc,
    double Open,
    double High,
    double Low,
    double Close,
    double Volume,
    string Provider = "Unknown");
