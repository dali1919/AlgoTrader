using AlgoTrader.Infrastructure;

namespace AlgoTrader.MarketData;

public sealed record MarketBarRejection(MarketBarInput Bar, string Reason, DateTimeOffset ObservedAtUtc);
