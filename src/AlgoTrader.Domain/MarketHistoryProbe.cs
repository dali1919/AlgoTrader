namespace AlgoTrader.Domain;

public sealed record MarketHistoryProbe(string SourceKey, DateOnly From, DateOnly To, DateTimeOffset ObservedAtUtc, DateTimeOffset RetryAfterUtc);
