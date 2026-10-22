namespace AlgoTrader.Technical.ML;

internal static class TechnicalTrendCalibration
{
    internal static double[] Apply(float[] scores, double inverseTemperature, double probabilityFloor)
    {
        if (scores is null || scores.Length < 2 || scores.Any(value => !float.IsFinite(value) || value < 0)
            || scores.Sum(value => (double)value) <= 0 || !double.IsFinite(inverseTemperature)
            || inverseTemperature < 0 || !double.IsFinite(probabilityFloor) || probabilityFloor is <= 0 or >= 1)
        {
            throw new ArgumentException("Finite nonnegative multiclass scores and a valid calibration parameter are required.");
        }
        var logits = scores.Select(value => Math.Log(Math.Max(probabilityFloor, value)) * inverseTemperature).ToArray();
        var maximum = logits.Max();
        var values = logits.Select(value => Math.Exp(value - maximum)).ToArray();
        var total = values.Sum();
        return values.Select(value => value / total).ToArray();
    }

    internal static double Fit(float[][] scores, int[] labels, TechnicalTrendCalibrationOptions options)
    {
        // This convex one-parameter likelihood fit sees only the purged calibration partition.
        double Loss(double inverseTemperature) => scores.Select((row, i) =>
            -Math.Log(Math.Max(options.ProbabilityFloor, Apply(row, inverseTemperature, options.ProbabilityFloor)[labels[i]]))).Average();
        var lower = options.MinimumInverseTemperature;
        var upper = options.MaximumInverseTemperature;
        for (var i = 0; i < options.SearchIterations; i++)
        {
            var left = lower + (upper - lower) / 3;
            var right = upper - (upper - lower) / 3;
            if (Loss(left) <= Loss(right))
            {
                upper = right;
            }
            else
            {
                lower = left;
            }
        }
        return new[] { options.MinimumInverseTemperature, options.MaximumInverseTemperature, (lower + upper) / 2 }.MinBy(Loss);
    }
}
