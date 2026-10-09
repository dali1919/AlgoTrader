using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Quant;

public static class Statistics
{
    public static double Mean(IEnumerable<double> x)
    {
        var a = x.ToArray();
        if (a.Length == 0)
        {
            throw new ArgumentException("Empty series");
        }

        return a.Average();
    }

    public static double Variance(IReadOnlyList<double> x)
    {
        if (x.Count < 2)
        {
            throw new ArgumentException("At least two samples required");
        }

        var m = x.Average();
        return x.Sum(v => (v - m) * (v - m)) / (x.Count - 1);
    }

    public static double Covariance(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        if (x.Count != y.Count || x.Count < 2)
        {
            throw new ArgumentException("Series must be aligned and have >=2 samples");
        }

        double a = x.Average(), b = y.Average();
        return Enumerable.Range(0, x.Count).Sum(i => (x[i] - a) * (y[i] - b)) / (x.Count - 1);
    }

    public static double[,] CovarianceMatrix(double[][] returns, double ridge = 1e-8)
    {
        if (returns.Length == 0 || returns.Any(r => r.Length != returns[0].Length))
        {
            throw new ArgumentException("Aligned assets required");
        }

        int n = returns.Length;
        var c = new double[n, n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                c[i, j] = Covariance(returns[i], returns[j]) + (i == j ? ridge : 0);
            }
        }

        return c;
    }

    public static double[] SimpleReturns(IReadOnlyList<double> prices)
    {
        if (prices.Count < 2 || prices.Any(p => p <= 0 || !double.IsFinite(p)))
        {
            throw new ArgumentException("Positive prices required");
        }

        return Enumerable.Range(1, prices.Count - 1).Select(i => prices[i] / prices[i - 1] - 1).ToArray();
    }

    public static double MaxDrawdown(IReadOnlyList<double> equity)
    {
        double peak = double.NegativeInfinity, dd = 0;
        foreach (var v in equity)
        {
            if (v <= 0)
            {
                throw new ArgumentException("Positive equity required");
            }

            peak = Math.Max(peak, v);
            dd = Math.Max(dd, 1 - v / peak);
        }

        return dd;
    }

    public static double Sharpe(IReadOnlyList<double> periodReturns, double riskFreePerPeriod = 0, int periodsPerYear = 252)
    {
        if (periodReturns.Count < 2)
        {
            return 0;
        }

        var excess = periodReturns.Select(r => r - riskFreePerPeriod).ToArray();
        var std = Math.Sqrt(Variance(excess));
        return std < 1e-14 ? 0 : Math.Sqrt(periodsPerYear) * excess.Average() / std;
    }
}
