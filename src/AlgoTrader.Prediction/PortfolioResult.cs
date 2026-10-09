namespace AlgoTrader.Prediction;

public sealed record PortfolioResult(string Strategy, PortfolioPoint[] Curve, PortfolioFill[] Fills, double TotalReturn, double MaximumDrawdown, double Costs, string[] Warnings);
