using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Quant;

public static class BlackScholes
{
    static double Pdf(double x) => Math.Exp(-0.5 * x * x) / Math.Sqrt(2 * Math.PI);
    // Abramowitz-Stegun approximation; max absolute CDF error ~7.5e-8.
    public static double Cdf(double x)
    {
        double z = Math.Abs(x), t = 1 / (1 + 0.2316419 * z);
        double p = 1 - Pdf(z) * t * (0.319381530 + t * (-0.356563782 + t * (1.781477937 + t * (-1.821255978 + t * 1.330274429))));
        return x >= 0 ? p : 1 - p;
    }

    public static BlackScholesResult Evaluate(bool isCall, double spot, double strike, double years, double rate, double volatility, double dividendYield = 0)
    {
        if (spot <= 0 || strike <= 0 || years <= 0 || volatility <= 0 || !double.IsFinite(spot + strike + years + rate + volatility + dividendYield))
        {
            throw new ArgumentException("Invalid option parameters");
        }

        var sq = Math.Sqrt(years);
        var d1 = (Math.Log(spot / strike) + (rate - dividendYield + 0.5 * volatility * volatility) * years) / (volatility * sq);
        var d2 = d1 - volatility * sq;
        var q = Math.Exp(-dividendYield * years);
        var r = Math.Exp(-rate * years);
        var phi = Pdf(d1);
        double price, delta, theta, rho;
        if (isCall)
        {
            price = spot * q * Cdf(d1) - strike * r * Cdf(d2);
            delta = q * Cdf(d1);
            theta = -spot * q * phi * volatility / (2 * sq) + dividendYield * spot * q * Cdf(d1) - rate * strike * r * Cdf(d2);
            rho = strike * years * r * Cdf(d2);
        }
        else
        {
            price = strike * r * Cdf(-d2) - spot * q * Cdf(-d1);
            delta = q * (Cdf(d1) - 1);
            theta = -spot * q * phi * volatility / (2 * sq) - dividendYield * spot * q * Cdf(-d1) + rate * strike * r * Cdf(-d2);
            rho = -strike * years * r * Cdf(-d2);
        }

        return new(price, delta, q * phi / (spot * volatility * sq), spot * q * phi * sq, theta, rho);
    }

    public static double ImpliedVolatility(bool isCall, double marketPrice, double spot, double strike, double years, double rate, double dividendYield = 0)
    {
        if (years <= 0 || spot <= 0 || strike <= 0)
        {
            throw new ArgumentException("Invalid contract");
        }

        double q = Math.Exp(-dividendYield * years), r = Math.Exp(-rate * years);
        double intrinsic = Math.Max(0, isCall ? spot * q - strike * r : strike * r - spot * q), upper = isCall ? spot * q : strike * r;
        if (marketPrice < intrinsic - 1e-8 || marketPrice >= upper)
        {
            throw new ArgumentOutOfRangeException(nameof(marketPrice), "Outside arbitrage bounds");
        }

        double lo = 1e-6, hi = 5;
        for (int i = 0; i < 110; i++)
        {
            double mid = (lo + hi) / 2;
            var p = Evaluate(isCall, spot, strike, years, rate, mid, dividendYield).Price;
            if (p < marketPrice)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return (lo + hi) / 2;
    }
}
