namespace AlgoTrader.Fundamental.ML;

internal static class FundamentalCalibration
{
    internal static double[] Apply(float[] scores, double inverseTemperature, double floor)
    {
        if (scores.Length < 2 || scores.Any(value => !float.IsFinite(value) || value < 0) || scores.Sum() <= 0)
        {
            throw new InvalidDataException("Native probabilities must be finite, nonnegative and nonempty.");
        }
        var logits = scores.Select(value => Math.Log(Math.Max(floor, value)) * inverseTemperature).ToArray();
        var maximum = logits.Max();
        var values = logits.Select(value => Math.Exp(value - maximum)).ToArray();
        return values.Select(value => value / values.Sum()).ToArray();
    }

    internal static double Fit(float[][] scores, int[] labels, double floor)
    {
        double Loss(double inverse) => scores.Select((score, index) => -Math.Log(Math.Max(floor, Apply(score, inverse, floor)[labels[index]]))).Average();
        var lower = 0.05;
        var upper = 5.0;
        for (var iteration = 0; iteration < 60; iteration++)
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
        return new[] { 1.0, 0.05, 5.0, (lower + upper) / 2 }.MinBy(Loss);
    }
}
