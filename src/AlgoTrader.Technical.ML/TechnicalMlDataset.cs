namespace AlgoTrader.Technical.ML;

public static class TechnicalMlDataset
{
    public const int FeatureCount = TechnicalFeatureBuilder.FeatureCount;
    public static IReadOnlyList<string> FeatureNames => TechnicalFeatureBuilder.FeatureNames;

    public static TechnicalMlRow[] Build(TechnicalMlSeries series, TechnicalMlProtocol protocol, TechnicalMlSeries? benchmark = null) =>
        BuildWithFeatures(series, protocol, TechnicalFeatureBuilder.Build(series), benchmark);

    internal static TechnicalMlRow[] BuildWithFeatures(TechnicalMlSeries series, TechnicalMlProtocol protocol,
        TechnicalFeatureFrame[] frames, TechnicalMlSeries? benchmark = null)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        ArgumentNullException.ThrowIfNull(series);
        protocol.Validate();
        if (series.Currency != protocol.Currency)
        {
            throw new ArgumentException("The series currency must match the target contract.");
        }
        var relative = protocol.TargetKind == "BenchmarkExcessReturn";
        if (relative && (benchmark is null || benchmark.Symbol != protocol.BenchmarkSymbol || benchmark.Symbol == series.Symbol
            || benchmark.PriceConvention != series.PriceConvention || benchmark.Currency != series.Currency))
        {
            throw new ArgumentException("An explicit distinct benchmark with the same price convention is required.");
        }
        if (relative)
        {
            TechnicalFeatureBuilder.Build(benchmark!);
        }
        var reference = benchmark?.Bars.ToDictionary(bar => bar.Session);
        var rows = new List<TechnicalMlRow>();
        for (var index = 0; index < frames.Length; index++)
        {
            var decision = index + 219;
            var end = decision + protocol.HorizonSessions;
            double? assetReturn = null;
            double? benchmarkReturn = null;
            DateTimeOffset? known = null;
            if (end < series.Bars.Length)
            {
                assetReturn = series.Bars[end].Close / series.Bars[decision + 1].Open * (1 - protocol.RoundTripCostBps / 10000) - 1;
                known = series.Bars[end].AvailableAt;
                if (relative)
                {
                    if (reference!.TryGetValue(series.Bars[decision + 1].Session, out var entry)
                        && reference.TryGetValue(series.Bars[end].Session, out var exit))
                    {
                        benchmarkReturn = exit.Close / entry.Open * (1 - protocol.BenchmarkCostBps / 10000) - 1;
                        known = exit.AvailableAt > known ? exit.AvailableAt : known;
                    }
                    else
                    {
                        assetReturn = null;
                        known = null;
                    }
                }
            }
            var target = relative ? assetReturn - benchmarkReturn : assetReturn;
            if (target.HasValue && !double.IsFinite(target.Value))
            {
                throw new ArgumentException("Finite target returns are required.");
            }
            rows.Add(new(series.Symbol, frames[index].AsOf, frames[index].Features, known, target,
                target.HasValue ? target.Value > protocol.TargetReturn : null, assetReturn, benchmarkReturn, frames[index].SourceSha256));
        }
        return rows.ToArray();
    }

    internal static double[] Ema(double[] values, int period) => TechnicalFeatureBuilder.Ema(values, period);
    internal static double[] Wilder(double[] values, int period, int start = 0) => TechnicalFeatureBuilder.Wilder(values, period, start);
}
