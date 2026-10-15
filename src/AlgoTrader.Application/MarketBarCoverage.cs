namespace AlgoTrader.Infrastructure;

public sealed record MarketBarCoverage(string Symbol, DateOnly? FirstDate, DateOnly? LastDate);
