using System.Globalization;
using System.Text.Json;
using AlgoTrader.Quant;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HistoricalIntelligence;

public static class HistoricalAnalytics
{
    // Uses last known bar strictly before information arrival; after-bar offsets are trading bars, not calendar days.
    public static IReadOnlyList<EventImpact> CalculateImpacts(HistoricalEvent ev, IReadOnlyList<HistoricalBar> asset, IReadOnlyList<HistoricalBar> benchmark, int[] horizons, double alpha = 0, double beta = 1)
    {
        if (horizons.Length == 0 || horizons.Any(h => h <= 0) || !double.IsFinite(alpha) || !double.IsFinite(beta))
        {
            throw new ArgumentException("Invalid horizons or factor coefficients");
        }

        static HistoricalBar[] Validate(IReadOnlyList<HistoricalBar> bars)
        {
            var ordered = bars.OrderBy(b => b.Timestamp).ToArray();
            if (ordered.Any(b => b.Close <= 0 || !double.IsFinite(b.Close)) || ordered.Zip(ordered.Skip(1)).Any(p => p.First.Timestamp == p.Second.Timestamp))
            {
                throw new ArgumentException("Prices must be finite, positive and unique by timestamp");
            }

            return ordered;
        }

        var a = Validate(asset);
        var b = Validate(benchmark);
        // Exact timestamp matching prevents silent use of mismatched trading calendars.
        var joined = (
            from x in a
            join y in b on x.Timestamp equals y.Timestamp
            orderby x.Timestamp
            select (Time: x.Timestamp, Asset: x.Close, Benchmark: y.Close)).ToArray();
        var start = Array.FindLastIndex(joined, x => x.Time < ev.FirstKnownAt);
        if (start < 0)
        {
            return Array.Empty<EventImpact>();
        }

        var result = new List<EventImpact>();
        foreach (var h in horizons.Distinct().Order())
        {
            if (start + h >= joined.Length)
            {
                continue;
            }

            var end = joined[start + h];
            var begin = joined[start];
            double ar = end.Asset / begin.Asset - 1, br = end.Benchmark / begin.Benchmark - 1;
            result.Add(new EventImpact(ev.Id, a.FirstOrDefault()?.Symbol ?? "", h, ar, br, ar - (alpha + beta * br), begin.Time, end.Time));
        }

        return result;
    }

    public static IReadOnlyList<AnalogMatch> FindAnalogs(HistoricalContext target, IReadOnlyList<(HistoricalEvent Event, HistoricalContext Context)> candidates, DateTimeOffset asOf, int take = 20)
    {
        if (take < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(take));
        }

        var ranked = new List<(HistoricalEvent Event, double Distance)>();
        foreach (var (ev, c) in candidates)
        {
            if (ev.FirstKnownAt >= asOf || ev.OccurredAt >= asOf || ev.Id == target.EventId)
            {
                continue;
            }

            double sum = 0;
            int count = 0;
            void Add(double? x, double? y, double scale)
            {
                if (x is not null && y is not null)
                {
                    sum += Math.Pow((x.Value - y.Value) / scale, 2);
                    count++;
                }
            }

            Add(target.Inflation, c.Inflation, 3);
            Add(target.PolicyRate, c.PolicyRate, 3);
            Add(target.Volatility, c.Volatility, 20);
            Add(target.ExpectedProbability, c.ExpectedProbability, .25);
            if (count == 0)
            {
                continue;
            }

            double distance = Math.Sqrt(sum / count) + (target.Regime is not null && c.Regime is not null && target.Regime != c.Regime ? 1 : 0);
            ranked.Add((ev, distance));
        }

        var nearest = ranked.OrderBy(x => x.Distance).Take(take).ToArray();
        if (nearest.Length == 0)
        {
            return Array.Empty<AnalogMatch>();
        }

        var weights = nearest.Select(x => Math.Exp(-Math.Min(50, x.Distance))).ToArray();
        var total = weights.Sum();
        return nearest.Select((x, i) => new AnalogMatch(x.Event.Id, x.Distance, weights[i] / total, x.Event)).ToArray();
    }

    public static ImpactForecast Forecast(string symbol, int horizon, IReadOnlyList<AnalogMatch> matches, IReadOnlyList<EventImpact> impacts)
    {
        var impactMap = impacts.Where(x => x.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase) && x.HorizonBars == horizon).GroupBy(x => x.EventId).ToDictionary(g => g.Key, g => g.First().AbnormalReturn);
        var selected = matches.Where(m => impactMap.ContainsKey(m.EventId)).ToArray();
        if (selected.Length < 3)
        {
            throw new InvalidOperationException("At least three historical analogs with observed impacts required");
        }

        double weightSum = selected.Sum(x => x.Weight);
        if (weightSum <= 0)
        {
            throw new InvalidOperationException("Invalid weights");
        }

        var points = selected.Select(x => (Value: impactMap[x.EventId], Weight: x.Weight / weightSum)).OrderBy(x => x.Value).ToArray();
        double mean = points.Sum(x => x.Value * x.Weight), variance = points.Sum(x => x.Weight * Math.Pow(x.Value - mean, 2));
        double Quantile(double p)
        {
            double cumulative = 0;
            foreach (var point in points)
            {
                cumulative += point.Weight;
                if (cumulative >= p)
                {
                    return point.Value;
                }
            }

            return points[^1].Value;
        }

        return new ImpactForecast(symbol, horizon, mean, Math.Sqrt(variance), Quantile(.05), Quantile(.5), Quantile(.95), points.Length, selected);
    }
}
