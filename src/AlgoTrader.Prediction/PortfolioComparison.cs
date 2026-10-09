namespace AlgoTrader.Prediction;

public sealed record PortfolioComparison(PortfolioResult RiskManaged, PortfolioResult BuyAndHold, PortfolioResult Momentum);
