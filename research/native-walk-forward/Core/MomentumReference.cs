using AlgoTrader.Technical.ML;

namespace NativeWalkForward;

public sealed class MomentumReference
{
    private readonly double[][] _probabilities;

    private MomentumReference(double[][] probabilities) => _probabilities = probabilities;

    public static int Bucket(float value) => value <= -.02f ? 0 : value >= .02f ? 2 : 1;

    public static MomentumReference Fit(TechnicalMlRow[] rows, TechnicalTrendProtocol protocol, DateTimeOffset fitCutoff)
    {
        if (rows.Length == 0 || rows.Any(row => row.LabelEndAt is null || row.LabelEndAt >= fitCutoff
            || row.ForwardReturn is null || !double.IsFinite(row.ForwardReturn.Value)
            || row.Features.Length != 50 || row.Features.Any(value => !float.IsFinite(value))))
        {
            throw new ArgumentException("Reference fitting requires finite labels strictly mature before its training cutoff.");
        }
        var counts = Enumerable.Range(0, 3).Select(_ => Enumerable.Repeat(1d, 5).ToArray()).ToArray();
        foreach (var row in rows)
        {
            counts[Bucket(row.Features[11])][protocol.Classify(row.ForwardReturn!.Value)]++;
        }
        return new(counts.Select(values => values.Select(value => value / values.Sum()).ToArray()).ToArray());
    }

    public double[] Predict(TechnicalMlRow row) => _probabilities[Bucket(row.Features[11])].ToArray();
}
