namespace AlgoTrader.Quant;

public sealed record FactorRegressionResult(double Intercept, double[] Betas, double RSquared, double ResidualStdDev, int Observations);
