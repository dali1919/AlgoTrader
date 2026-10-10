namespace AlgoTrader.Quant;

public static class RiskAnalytics
{
    // Positive VaR/CVaR represent losses; empirical lower tail, no normality assumption.
    public static RiskReport Evaluate(IReadOnlyList<double> dailyReturns, double confidence = 0.95, double annualRiskFree = 0)
    {
        if (dailyReturns.Count < 30 || !double.IsFinite(confidence) || confidence <= 0 || confidence >= 1 || !double.IsFinite(annualRiskFree) || dailyReturns.Any(x => !double.IsFinite(x) || x <= -1))
        {
            throw new ArgumentException("At least 30 finite daily returns > -100% required");
        }

        var ordered = dailyReturns.OrderBy(x => x).ToArray();
        var tailCount = Math.Max(1, (int)Math.Ceiling((1 - confidence) * ordered.Length));
        var varLoss = Math.Max(0, -ordered[tailCount - 1]);
        var cvar = Math.Max(0, -ordered.Take(tailCount).Average());
        double equity = 1, peak = 1, dd = 0;
        foreach (var r in dailyReturns)
        {
            equity *= 1 + r;
            peak = Math.Max(peak, equity);
            dd = Math.Max(dd, 1 - equity / peak);
        }

        return new(varLoss, cvar, Math.Sqrt(Statistics.Variance(dailyReturns) * 252), dd, Statistics.Sharpe(dailyReturns, annualRiskFree / 252), dailyReturns.Count);
    }
}
