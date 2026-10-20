namespace AlgoTrader.Technical.ML;

internal sealed class TechnicalFeatureExtensions
{
    private readonly TechnicalMlBar[] _bars;
    private readonly double[] _close;
    private readonly double[] _gain7;
    private readonly double[] _loss7;
    private readonly double[] _gain28;
    private readonly double[] _loss28;
    private readonly double[] _atr7;
    private readonly double[] _atr28;

    public TechnicalFeatureExtensions(TechnicalMlBar[] bars, double[] gains, double[] losses, double[] ranges)
    {
        _bars = bars;
        _close = bars.Select(bar => bar.Close).ToArray();
        _gain7 = TechnicalFeatureBuilder.Wilder(gains, 7, 1);
        _loss7 = TechnicalFeatureBuilder.Wilder(losses, 7, 1);
        _gain28 = TechnicalFeatureBuilder.Wilder(gains, 28, 1);
        _loss28 = TechnicalFeatureBuilder.Wilder(losses, 28, 1);
        _atr7 = TechnicalFeatureBuilder.Wilder(ranges, 7, 1);
        _atr28 = TechnicalFeatureBuilder.Wilder(ranges, 28, 1);
    }

    public double[] Extend(double[] original, int index)
    {
        var price = _close[index];
        double Average(int period, int lag = 0) => _close.Skip(index - period + 1 - lag).Take(period).Average();
        double Return(int period) => price / _close[index - period] - 1;
        double High(int period) => _bars.Skip(index - period + 1).Take(period).Max(bar => bar.High);
        double Low(int period) => _bars.Skip(index - period + 1).Take(period).Min(bar => bar.Low);
        double Volatility(int period, bool downside = false)
        {
            var changes = Enumerable.Range(index - period + 1, period).Select(i => Math.Log(_close[i] / _close[i - 1])).ToArray();
            return downside ? Math.Sqrt(changes.Average(value => Math.Pow(Math.Min(0, value), 2)))
                : Math.Sqrt(changes.Sum(value => Math.Pow(value - changes.Average(), 2)) / (period - 1));
        }
        static double Rsi(double gain, double loss) => gain + loss == 0 ? .5 : gain / (gain + loss);
        var mean = Average(20);
        var deviation = Math.Sqrt(_close.Skip(index - 19).Take(20).Average(value => Math.Pow(value - mean, 2)));
        var bar = _bars[index];
        var high14 = High(14);
        var low14 = Low(14);
        var travel = Enumerable.Range(index - 19, 20).Sum(i => Math.Abs(_close[i] - _close[i - 1]));
        var volumeBars = _bars.Skip(index - 59).Take(60).ToArray();
        var volumeAvailable = volumeBars.All(value => value.VolumeQualified && value.Volume.HasValue && double.IsFinite(value.Volume.Value) && value.Volume >= 0)
            && volumeBars.Sum(value => value.Volume!.Value) > 0 && volumeBars.TakeLast(20).Sum(value => value.Volume!.Value) > 0;
        double ratio20 = 0, ratio60 = 0, signed = 0, correlation = 0;
        if (volumeAvailable)
        {
            var volumes = volumeBars.TakeLast(20).Select(value => value.Volume!.Value).ToArray();
            var changes = Enumerable.Range(index - 19, 20).Select(i => Math.Log(_close[i] / _close[i - 1])).ToArray();
            ratio20 = bar.Volume!.Value / volumes.Average();
            ratio60 = bar.Volume.Value / volumeBars.Average(value => value.Volume!.Value);
            signed = volumes.Select((value, i) => value * Math.Sign(changes[i])).Sum() / volumes.Sum();
            var covariance = volumes.Select((value, i) => (value - volumes.Average()) * (changes[i] - changes.Average())).Sum();
            var denominator = Math.Sqrt(volumes.Sum(value => Math.Pow(value - volumes.Average(), 2)) * changes.Sum(value => Math.Pow(value - changes.Average(), 2)));
            correlation = denominator == 0 ? 0 : covariance / denominator;
        }
        double[] extra = [Return(1), Return(10), Return(40), Return(120), price / Average(5) - 1,
            price / Average(10) - 1, price / Average(100) - 1, mean / Average(20, 5) - 1,
            Average(200) / Average(200, 20) - 1, Rsi(_gain7[index], _loss7[index]), Rsi(_gain28[index], _loss28[index]),
            _atr7[index] / price, _atr28[index] / price, Volatility(5), Volatility(60), Volatility(20, true),
            deviation == 0 ? .5 : (price - (mean - 2 * deviation)) / (4 * deviation),
            high14 == low14 ? .5 : (price - low14) / (high14 - low14), price / High(20) - 1,
            price / Low(20) - 1, (bar.High - bar.Low) / price, (bar.Close - bar.Open) / price,
            (bar.High - Math.Max(bar.Close, bar.Open)) / price, (Math.Min(bar.Close, bar.Open) - bar.Low) / price,
            bar.Open / _close[index - 1] - 1, price / _close.Skip(index - 59).Take(60).Max() - 1,
            price / Low(60) - 1, price / High(120) - 1, price / Low(120) - 1,
            travel == 0 ? 0 : (price - _close[index - 20]) / travel, ratio20, ratio60, signed, correlation,
            volumeAvailable ? 1 : 0, bar.High == bar.Low ? 0 : (2 * price - bar.High - bar.Low) / (bar.High - bar.Low)];
        return original.Concat(extra).ToArray();
    }
}
