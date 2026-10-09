using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Quant;

public static class Capm
{
    public static CapmResult Fit(IReadOnlyList<double> assetReturns, IReadOnlyList<double> marketReturns, double annualRiskFreeRate, int periodsPerYear = 252)
    {
        if (periodsPerYear <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(periodsPerYear));
        }

        var varM = Statistics.Variance(marketReturns);
        if (varM < 1e-18)
        {
            throw new ArgumentException("Market variance is zero");
        }

        var beta = Statistics.Covariance(assetReturns, marketReturns) / varM;
        var alpha = assetReturns.Average() - beta * marketReturns.Average();
        var varA = Statistics.Variance(assetReturns);
        var r2 = varA < 1e-18 ? 0 : Math.Clamp(beta * beta * varM / varA, 0, 1);
        var marketAnnual = marketReturns.Average() * periodsPerYear;
        return new(alpha, beta, r2, annualRiskFreeRate + beta * (marketAnnual - annualRiskFreeRate));
    }
}
