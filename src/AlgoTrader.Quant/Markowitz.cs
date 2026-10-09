using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Quant;

public static class Markowitz
{
    // Long-only mean-variance optimization using projected gradient on the probability simplex.
    public static PortfolioSolution Optimize(double[] annualExpectedReturns, double[,] annualCovariance, double riskAversion = 3, int iterations = 12000, double tolerance = 1e-11)
    {
        int n = annualExpectedReturns.Length;
        if (n == 0 || annualCovariance.GetLength(0) != n || annualCovariance.GetLength(1) != n || riskAversion <= 0)
        {
            throw new ArgumentException("Invalid optimization input");
        }

        if (annualExpectedReturns.Any(x => !double.IsFinite(x)))
        {
            throw new ArgumentException("Non-finite return");
        }

        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++)
            {
                if (!double.IsFinite(annualCovariance[i, j]) || Math.Abs(annualCovariance[i, j] - annualCovariance[j, i]) > 1e-7)
                {
                    throw new ArgumentException("Covariance must be finite and symmetric");
                }
            }
        }

        var w = Enumerable.Repeat(1.0 / n, n).ToArray();
        double maxRow = 0;
        for (int i = 0; i < n; i++)
        {
            double sum = 0;
            for (int j = 0; j < n; j++)
            {
                sum += Math.Abs(annualCovariance[i, j]);
            }

            maxRow = Math.Max(maxRow, sum);
        }

        double step = 1 / (riskAversion * Math.Max(maxRow, 1e-8));
        int iter = 0;
        for (; iter < iterations; iter++)
        {
            var gradient = new double[n];
            for (int i = 0; i < n; i++)
            {
                gradient[i] = -annualExpectedReturns[i];
                for (int j = 0; j < n; j++)
                {
                    gradient[i] += riskAversion * annualCovariance[i, j] * w[j];
                }
            }

            var next = ProjectSimplex(Enumerable.Range(0, n).Select(i => w[i] - step * gradient[i]).ToArray());
            var diff = Enumerable.Range(0, n).Sum(i => Math.Abs(next[i] - w[i]));
            w = next;
            if (diff < tolerance)
            {
                break;
            }
        }

        double ret = 0, var = 0;
        for (int i = 0; i < n; i++)
        {
            ret += w[i] * annualExpectedReturns[i];
            for (int j = 0; j < n; j++)
            {
                var += w[i] * annualCovariance[i, j] * w[j];
            }
        }

        return new(w, ret, Math.Sqrt(Math.Max(0, var)), ret - riskAversion * var / 2, iter);
    }

    public static double[] ProjectSimplex(double[] v)
    {
        var sorted = v.OrderByDescending(x => x).ToArray();
        double sum = 0, theta = 0;
        int rho = 0;
        for (int i = 0; i < sorted.Length; i++)
        {
            sum += sorted[i];
            var t = (sum - 1) / (i + 1);
            if (sorted[i] > t)
            {
                rho = i + 1;
                theta = t;
            }
        }

        if (rho == 0)
        {
            throw new ArgumentException("Empty simplex");
        }

        return v.Select(x => Math.Max(0, x - theta)).ToArray();
    }

    public static PortfolioSolution OptimizeFromDailyReturns(double[][] returns, double annualRiskAversion = 3)
    {
        var mu = returns.Select(r => r.Average() * 252).ToArray();
        var cov = Statistics.CovarianceMatrix(returns);
        for (int i = 0; i < mu.Length; i++)
        {
            for (int j = 0; j < mu.Length; j++)
            {
                cov[i, j] *= 252;
            }
        }

        return Optimize(mu, cov, annualRiskAversion);
    }
}
