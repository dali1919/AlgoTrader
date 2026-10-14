using AlgoTrader.Domain;

namespace AlgoTrader.Risk;

public static class RiskCalculator
{
    public const string Version = "risk-simple-return-complete-intervals-v1";

    public static RiskAnalysis Calculate(RiskSeries[] series, DateTimeOffset asOf, RiskCalculationOptions options)
    {
        if (series.Length is < 1 or > 20 || series.Select(value => value.Symbol).Distinct(StringComparer.Ordinal).Count() != series.Length
            || options.MinimumReturns is < 2 or > 10000 || options.AnnualSessions is < 1 or > 366
            || !double.IsFinite(options.PriceShock) || options.PriceShock <= -1 || options.PriceShock > 10
            || options.Calendar != "intersection-observed-sessions")
        {
            throw new ArgumentException("Invalid risk universe or calculation policy.");
        }
        var ordered = series.OrderBy(value => value.Symbol, StringComparer.Ordinal).ToArray();
        var returns = new List<Dictionary<(DateTimeOffset Start, DateTimeOffset End), double>>();
        foreach (var item in ordered)
        {
            var bars = item.Observations.OrderBy(value => value.AvailableAtUtc).ToArray();
            if (bars.Length is < 3 or > 10001 || bars.Any(value => value.Symbol != item.Symbol || value.AvailableAtUtc > asOf
                || !double.IsFinite(value.Close) || value.Close <= 0 || value.BarSize != "1d")
                || bars.Select(value => value.AvailableAtUtc).Distinct().Count() != bars.Length
                || bars.Select(value => (value.Provider, value.InstrumentId, value.CatalogVersionId, value.Adjustment)).Distinct().Count() != 1)
            {
                throw new ArgumentException("Risk bars must have unique admissible sessions and one consistent daily price basis.");
            }
            var values = new Dictionary<(DateTimeOffset Start, DateTimeOffset End), double>();
            for (var index = 1; index < bars.Length; index++)
            {
                var value = bars[index].Close / bars[index - 1].Close - 1;
                if (!double.IsFinite(value))
                {
                    throw new ArgumentException("Nonfinite risk return.");
                }
                values.Add((bars[index - 1].AvailableAtUtc, bars[index].AvailableAtUtc), value);
            }
            returns.Add(values);
        }
        var intervals = returns[0].Keys.Where(key => returns.All(values => values.ContainsKey(key))).OrderBy(value => value.End).ToArray();
        if (intervals.Length < options.MinimumReturns)
        {
            throw new ArgumentException("Insufficient identical observed return intervals; no prices are filled.");
        }
        var warnings = new List<string>();
        if (returns.Any(values => values.Count != intervals.Length))
        {
            warnings.Add("unaligned-return-intervals-excluded");
        }
        var vectors = returns.Select(values => intervals.Select(key => values[key]).ToArray()).ToArray();
        var centered = vectors.Select(values => values.Select(value => value - values.Average()).ToArray()).ToArray();
        var variances = centered.Select(values => values.Sum(value => value * value) / (intervals.Length - 1)).ToArray();
        if (variances.Any(value => !double.IsFinite(value) || value < 0 || !double.IsFinite(value * options.AnnualSessions)))
        {
            throw new ArgumentException("Risk variance exceeds the finite numerical profile.");
        }
        var matrix = Enumerable.Range(0, ordered.Length).Select(_ => new double?[ordered.Length]).ToArray();
        var metrics = new List<AnalysisMetric>();
        for (var row = 0; row < ordered.Length; row++)
        {
            var symbol = ordered[row].Symbol;
            metrics.Add(new(symbol + ".annualized-volatility", Math.Sqrt(variances[row] * options.AnnualSessions), "fraction/year^0.5", "sample-variance(simple-close-returns,n-1)*annual-sessions:" + options.AnnualSessions));
            metrics.Add(new(symbol + ".mean-session-return", vectors[row].Average(), "fraction/session", "arithmetic-mean-identical-observed-intervals"));
            metrics.Add(new(symbol + ".price-stress", options.PriceShock, "fraction", "standalone-configured-parallel-price-shock"));
            if (variances[row] == 0)
            {
                warnings.Add("constant-series:" + symbol);
            }
            for (var column = 0; column < ordered.Length; column++)
            {
                if (column >= row && variances[row] > 0 && variances[column] > 0)
                {
                    // This complete-case normalized Gram matrix is symmetric and positive semidefinite by construction.
                    var covariance = centered[row].Zip(centered[column], (left, right) => left * right).Sum() / (intervals.Length - 1);
                    var correlation = covariance / Math.Sqrt(variances[row]) / Math.Sqrt(variances[column]);
                    if (!double.IsFinite(correlation))
                    {
                        throw new ArgumentException("Risk correlation exceeds the finite numerical profile.");
                    }
                    matrix[row][column] = row == column ? 1 : Math.Clamp(correlation, -1, 1);
                    matrix[column][row] = matrix[row][column];
                }
            }
        }
        return new(ordered.Select(value => value.Symbol).ToArray(), intervals.Select(value => value.End).ToArray(), metrics.ToArray(), matrix, warnings.ToArray(), false)
        {
            IntervalStarts = intervals.Select(value => value.Start).ToArray(),
            Options = options
        };
    }
}
