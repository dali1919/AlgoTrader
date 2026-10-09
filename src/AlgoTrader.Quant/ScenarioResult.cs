namespace AlgoTrader.Quant;

public sealed record ScenarioResult(double ExpectedReturn, double Variance, double LossProbability, double[] ScenarioReturns);
