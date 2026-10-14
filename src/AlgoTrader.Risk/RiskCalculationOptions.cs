namespace AlgoTrader.Risk;

public sealed record RiskCalculationOptions(int MinimumReturns = 20, int AnnualSessions = 252, double PriceShock = -0.2, string Calendar = "intersection-observed-sessions");
