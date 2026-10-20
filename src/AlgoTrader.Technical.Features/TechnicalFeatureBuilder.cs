namespace AlgoTrader.Technical.ML;

public static class TechnicalFeatureBuilder
{
    public const int FeatureCount = 50;
    public const string SchemaId = "technical-unweighted-50-v2";
    public static IReadOnlyList<string> FeatureNames
    {
        get;
    } = Array.AsReadOnly<string>(["gapSma20", "gapSma50", "gapSma200", "slopeSma50",
        "rsi14", "macdRelative", "macdHistogramRelative", "atr14Relative", "adx14", "return5", "return20",
        "return60", "volatility20", "bollingerWidth20", "return1", "return10", "return40", "return120",
        "gapSma5", "gapSma10", "gapSma100", "slopeSma20", "slopeSma200", "rsi7", "rsi28",
        "atr7Relative", "atr28Relative", "volatility5", "volatility60", "downsideVolatility20",
        "bollingerPosition20", "stochasticK14", "gapDonchianHigh20", "gapDonchianLow20",
        "rangeRelative", "bodyRelative", "upperWickRelative", "lowerWickRelative", "overnightGap",
        "drawdown60", "gapLow60", "gapHigh120", "gapLow120", "efficiency20",
        "volumeRatio20", "volumeRatio60", "signedVolume20", "volumeReturnCorrelation20",
        "qualifiedVolumeAvailable", "closeLocation"]);

    public static TechnicalFeatureFrame[] Build(TechnicalMlSeries series)
    {
        ArgumentNullException.ThrowIfNull(series);
        ArgumentNullException.ThrowIfNull(series.Bars);
        var bars = series.Bars;
        if (string.IsNullOrWhiteSpace(series.Symbol) || series.PriceConvention != "SplitAdjustedOHLCNoDividends"
            || bars.Length < 220 || bars.Where((bar, i) =>
                bar is null || bar.AvailableAt.Offset != TimeSpan.Zero
                || DateOnly.FromDateTime(bar.AvailableAt.UtcDateTime) != bar.Session || i > 0 && (bar.Session <= bars[i - 1].Session || bar.AvailableAt <= bars[i - 1].AvailableAt)
                || new[] { bar.Open, bar.High, bar.Low, bar.Close }.Any(value => !double.IsFinite(value) || value <= 0)
                || bar.VolumeQualified && (bar.Volume is null || !double.IsFinite(bar.Volume.Value) || bar.Volume < 0)
                || bar.Low > Math.Min(bar.Open, bar.Close) || bar.High < Math.Max(bar.Open, bar.Close)).Any())
        {
            throw new ArgumentException("At least 220 ordered, coherent, split-adjusted OHLC bars are required; dividends are excluded.");
        }
        var close = bars.Select(bar => bar.Close).ToArray();
        var ema12 = Ema(close, 12);
        var ema26 = Ema(close, 26);
        var macd = close.Select((_, i) => i < 25 ? 0 : ema12[i] - ema26[i]).ToArray();
        var signalTail = Ema(macd.Skip(25).ToArray(), 9);
        var trueRange = new double[bars.Length];
        var plusDm = new double[bars.Length];
        var minusDm = new double[bars.Length];
        var gains = new double[bars.Length];
        var losses = new double[bars.Length];
        for (var i = 1; i < bars.Length; i++)
        {
            trueRange[i] = Math.Max(bars[i].High - bars[i].Low,
                Math.Max(Math.Abs(bars[i].High - close[i - 1]), Math.Abs(bars[i].Low - close[i - 1])));
            var up = bars[i].High - bars[i - 1].High;
            var down = bars[i - 1].Low - bars[i].Low;
            plusDm[i] = up > down && up > 0 ? up : 0;
            minusDm[i] = down > up && down > 0 ? down : 0;
            gains[i] = Math.Max(close[i] - close[i - 1], 0);
            losses[i] = Math.Max(close[i - 1] - close[i], 0);
        }
        var atr = Wilder(trueRange, 14, 1);
        var plus = Wilder(plusDm, 14, 1);
        var minus = Wilder(minusDm, 14, 1);
        var averageGain = Wilder(gains, 14, 1);
        var averageLoss = Wilder(losses, 14, 1);
        var dx = plus.Select((value, i) => plus[i] + minus[i] == 0 ? 0 : 100 * Math.Abs(value - minus[i]) / (value + minus[i])).ToArray();
        var adxTail = Wilder(dx.Skip(14).ToArray(), 14);
        var rows = new List<TechnicalFeatureFrame>();
        var extensions = new TechnicalFeatureExtensions(bars, gains, losses, trueRange);
        using var source = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var bar in bars.Take(219))
        {
            source.AppendData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bar));
        }
        for (var t = 219; t < bars.Length; t++)
        {
            var average20 = close.Skip(t - 19).Take(20).Average();
            var average50 = close.Skip(t - 49).Take(50).Average();
            var average200 = close.Skip(t - 199).Take(200).Average();
            var previous50 = close.Skip(t - 59).Take(50).Average();
            var variance20 = close.Skip(t - 19).Take(20).Average(value => Math.Pow(value - average20, 2));
            var returns = Enumerable.Range(t - 19, 20).Select(i => Math.Log(close[i] / close[i - 1])).ToArray();
            var returnMean = returns.Average();
            var volatility = Math.Sqrt(returns.Sum(value => Math.Pow(value - returnMean, 2)) / 19);
            var rsi = averageGain[t] + averageLoss[t] == 0 ? 0.5 : averageGain[t] / (averageGain[t] + averageLoss[t]);
            double[] values = [close[t] / average20 - 1, close[t] / average50 - 1, close[t] / average200 - 1,
                average50 / previous50 - 1, rsi, macd[t] / close[t], (macd[t] - signalTail[t - 25]) / close[t],
                atr[t] / close[t], adxTail[t - 14] / 100, close[t] / close[t - 5] - 1, close[t] / close[t - 20] - 1,
                close[t] / close[t - 60] - 1, volatility, 4 * Math.Sqrt(variance20) / average20];
            var features = extensions.Extend(values, t).Select(value => (float)value).ToArray();
            if (features.Any(value => !float.IsFinite(value)))
            {
                throw new ArgumentException("Non-finite technical features.");
            }
            source.AppendData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(bars[t]));
            rows.Add(new(series.Symbol, bars[t].AvailableAt, features, Convert.ToHexString(source.GetCurrentHash())));
        }
        return rows.ToArray();
    }

    internal static double[] Ema(double[] values, int period)
    {
        var result = new double[values.Length];
        result[period - 1] = values.Take(period).Average();
        for (var i = period; i < values.Length; i++)
        {
            result[i] = 2.0 / (period + 1) * values[i] + (1 - 2.0 / (period + 1)) * result[i - 1];
        }
        return result;
    }

    internal static double[] Wilder(double[] values, int period, int start = 0)
    {
        var result = new double[values.Length];
        result[start + period - 1] = values.Skip(start).Take(period).Average();
        for (var i = start + period; i < values.Length; i++)
        {
            result[i] = ((period - 1) * result[i - 1] + values[i]) / period;
        }
        return result;
    }
}
