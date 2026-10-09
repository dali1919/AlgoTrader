namespace AlgoTrader.Prediction;

public sealed record PortfolioFill(string Symbol, DateTimeOffset At, double Units, double Price, double Cost);
