namespace AlgoTrader.Prediction;

public sealed record PortfolioPoint(DateTimeOffset At, double Equity, double Cash, double Drawdown);
