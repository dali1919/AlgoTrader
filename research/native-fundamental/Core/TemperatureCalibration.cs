namespace NativeFundamental;

public static class TemperatureCalibration
{
    // Equivalent to the native Short calibration; technical-only parity is a blocking study control.
    public static double[] Apply(float[] scores, double inverse)
    {
        if (scores.Length != 5 || scores.Any(value => !float.IsFinite(value) || value < 0) || scores.Sum(value => (double)value) <= 0
            || !double.IsFinite(inverse) || inverse is < 0 or > 10)
        {
            throw new ArgumentException("Finite native five-class scores and registered temperature bounds are required.");
        }
        var logits = scores.Select(value => Math.Log(Math.Max(1e-15, value)) * inverse).ToArray();
        var values = logits.Select(value => Math.Exp(value - logits.Max())).ToArray();
        return values.Select(value => value / values.Sum()).ToArray();
    }

    public static double Fit(float[][] scores, int[] labels)
    {
        double Loss(double inverse) => scores.Select((row, index) => -Math.Log(Math.Max(1e-15, Apply(row, inverse)[labels[index]]))).Average();
        var lower = 0d;
        var upper = 10d;
        for (var iteration = 0; iteration < 80; iteration++)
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
        return new[] { 0d, 10d, (lower + upper) / 2 }.MinBy(Loss);
    }
}
