namespace AlgoTrader.Quant;

public sealed record RiskReport(double HistoricalVaR, double HistoricalCVaR, double AnnualizedVolatility, double MaximumDrawdown, double Sharpe, int Observations);
