namespace AlgoTrader.Ensemble.ML;

internal static class LearnedEnsembleCalibration
{
    internal static double[] Apply(float[] scores, double inverseTemperature, double floor)
    {
        if (scores.Length < 2 || scores.Any(value => !float.IsFinite(value) || value < 0) || scores.Sum(value => (double)value) <= 0)
        {
            throw new InvalidDataException("Finite nonnegative native probabilities are required.");
        }
        var logits = scores.Select(value => Math.Log(Math.Max(floor, value)) * inverseTemperature).ToArray();
        var maximum = logits.Max();
        var values = logits.Select(value => Math.Exp(value - maximum)).ToArray();
        var total = values.Sum();
        return values.Select(value => value / total).ToArray();
    }

    internal static double Fit(float[][] scores, int[] labels, double[] weights, double floor)
    {
        double Loss(double inverse) => scores.Select((score, index) =>
            -Math.Log(Math.Max(floor, Apply(score, inverse, floor)[labels[index]])) * weights[index]).Sum() / weights.Sum();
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
