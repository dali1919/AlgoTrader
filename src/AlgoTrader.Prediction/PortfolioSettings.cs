namespace AlgoTrader.Prediction;

public sealed record PortfolioSettings(double InitialCash = 100000, double FeeBps = 5, double SlippageBps = 5, double ExitProbability = 0.6, double ReentryProbability = 0.35, int MaximumSignalAgeDays = 20, double MaximumWeight = 0.2);
