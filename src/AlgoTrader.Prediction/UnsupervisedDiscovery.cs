using System.Security.Cryptography;
using System.Text;

namespace AlgoTrader.Prediction;

// Discovery is label-free: no event names or crisis dates are embedded in this engine.
public sealed record MarketObservation(string Symbol, DateTimeOffset At, double AdjustedClose);
public sealed record DiscoveryEvidenceObservation(string Id, DateTimeOffset PublishedAt, DateTimeOffset FirstObservedAt,
    string SourceUrl, string Feature, double Intensity, string? Text = null);
public sealed record DiscoveredShock(string Id, string Symbol, DateTimeOffset At, double Return,
    double RobustZ, string Direction);
public sealed record PrecursorAssociation(string Feature, int ExposedWindows, int ExposedShocks,
    int UnexposedWindows, int UnexposedShocks, double ExposedRate, double BaselineRate,
    double SmoothedRiskRatio);
public sealed record DiscoveryReport(string DataFingerprint, int Assets, int EligibleDays,
    DiscoveredShock[] Shocks, PrecursorAssociation[] Associations, string[] Warnings);
public sealed record DiscoverySettings(int MaxAssets = 500, int Lookback = 90, int MinHistory = 40,
    double ShockThreshold = 4, int PrecursorDays = 30, int ForecastDays = 10,
    int EmbargoDays = 10, int MinimumExposure = 10);

public static class UnsupervisedMarketDiscovery
{
    public static DiscoveryReport Analyze(IEnumerable<MarketObservation> observations,
        IEnumerable<DiscoveryEvidenceObservation> evidence, DateTimeOffset trainingCutoff,
        DiscoverySettings? settings = null)
    {
        var cfg = settings ?? new();
        if (cfg.MaxAssets is < 1 or > 500 || cfg.Lookback < 30 || cfg.MinHistory < 20 ||
            cfg.MinHistory > cfg.Lookback || cfg.ShockThreshold <= 0 || cfg.PrecursorDays < 1 ||
            cfg.ForecastDays < 1 || cfg.EmbargoDays < 0 || cfg.MinimumExposure < 1)
            throw new ArgumentOutOfRangeException(nameof(settings));
        var bars = observations.Where(x => x.At <= trainingCutoff).OrderBy(x => x.Symbol, StringComparer.Ordinal)
            .ThenBy(x => x.At).ToArray();
        if (bars.Length == 0) throw new InvalidOperationException("No historical market observations");
        if (bars.Any(x => string.IsNullOrWhiteSpace(x.Symbol) || !double.IsFinite(x.AdjustedClose) || x.AdjustedClose <= 0))
            throw new ArgumentException("Invalid adjusted prices");
        int assets = bars.Select(x => x.Symbol).Distinct(StringComparer.Ordinal).Count();
        if (assets > cfg.MaxAssets || assets > 500) throw new InvalidOperationException("Asset cap exceeded");
        var signals = evidence.Where(x => x.PublishedAt <= trainingCutoff && x.FirstObservedAt <= trainingCutoff).ToArray();
        if (signals.Any(x => x.FirstObservedAt < x.PublishedAt || !double.IsFinite(x.Intensity) ||
            !Uri.TryCreate(x.SourceUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
            throw new ArgumentException("Invalid evidence provenance");
        var shocks = new List<DiscoveredShock>();
        var days = new SortedSet<DateTimeOffset>();
        foreach (var series in bars.GroupBy(x => x.Symbol, StringComparer.Ordinal))
        {
            var prices = series.ToArray();
            if (prices.Select(x => x.At).Distinct().Count() != prices.Length)
                throw new ArgumentException($"Duplicate timestamp for {series.Key}");
            var returns = new double[prices.Length];
            for (int i = 1; i < prices.Length; i++) returns[i] = Math.Log(prices[i].AdjustedClose / prices[i - 1].AdjustedClose);
            for (int i = cfg.MinHistory + 1; i < prices.Length; i++)
            {
                days.Add(prices[i].At);
                var history = returns.Skip(Math.Max(1, i - cfg.Lookback)).Take(i - Math.Max(1, i - cfg.Lookback)).ToArray();
                if (history.Length < cfg.MinHistory) continue;
                var median = Median(history);
                var mad = Median(history.Select(x => Math.Abs(x - median)).ToArray());
                // Floor avoids infinite scores in quiet or quantized markets.
                var scale = Math.Max(1.4826 * mad, 1e-4);
                var z = (returns[i] - median) / scale;
                if (Math.Abs(z) >= cfg.ShockThreshold)
                    shocks.Add(new DiscoveredShock($"{series.Key}:{prices[i].At:O}", series.Key,
                        prices[i].At, returns[i], z, z > 0 ? "up" : "down"));
            }
        }
        var orderedDays = days.ToArray();
        var associations = new List<PrecursorAssociation>();
        // Labels are generated from future shocks, but the evidence window closes at decision time.
        // Embargo excludes windows near cutoff whose future outcome has not matured.
        var decisions = orderedDays.Where(d => d.AddDays(cfg.ForecastDays + cfg.EmbargoDays) <= trainingCutoff).ToArray();
        foreach (var feature in signals.Select(x => x.Feature).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        {
            int exposed = 0, exposedShocks = 0, control = 0, controlShocks = 0;
            foreach (var day in decisions)
            {
                bool seen = signals.Any(x => x.Feature == feature && x.Intensity > 0 &&
                    x.PublishedAt <= day && x.FirstObservedAt <= day &&
                    x.PublishedAt >= day.AddDays(-cfg.PrecursorDays));
                bool shock = shocks.Any(x => x.At > day && x.At <= day.AddDays(cfg.ForecastDays));
                if (seen) { exposed++; if (shock) exposedShocks++; }
                else { control++; if (shock) controlShocks++; }
            }
            if (exposed < cfg.MinimumExposure || control < cfg.MinimumExposure) continue;
            var rate = (double)exposedShocks / exposed;
            var baseRate = (double)controlShocks / control;
            var ratio = ((exposedShocks + 1.0) / (exposed + 2.0)) /
                ((controlShocks + 1.0) / (control + 2.0));
            associations.Add(new PrecursorAssociation(feature, exposed, exposedShocks, control,
                controlShocks, rate, baseRate, ratio));
        }
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",
            bars.Select(x => $"{x.Symbol}|{x.At:O}|{x.AdjustedClose:R}").Concat(
            signals.OrderBy(x => x.Id, StringComparer.Ordinal).Select(x => $"{x.Id}|{x.FirstObservedAt:O}|{x.Feature}|{x.Intensity:R}"))))));
        var warnings = new List<string> { "Retrospective associations are not causal explanations or calibrated forecasts.",
            "Validate all selected features on later untouched periods; account for multiple testing and overlapping windows." };
        if (shocks.Count < 20) warnings.Add("Few discovered shocks; estimates may be unstable.");
        if (associations.Count == 0) warnings.Add("Insufficient exposed/control samples for precursor analysis.");
        return new DiscoveryReport(fingerprint, assets, decisions.Length, shocks.ToArray(),
            associations.OrderByDescending(x => x.SmoothedRiskRatio).ToArray(), warnings.ToArray());
    }

    private static double Median(double[] values)
    {
        Array.Sort(values);
        return values.Length % 2 == 0 ? (values[values.Length / 2 - 1] + values[values.Length / 2]) / 2
            : values[values.Length / 2];
    }
}
