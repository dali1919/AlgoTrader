namespace NativeWalkForward;

public static class ProbabilityMetrics
{
    public static ProbabilityScore Score(double[] probabilities, int label)
    {
        if (label is < 0 or > 4 || probabilities.Length != 5
            || probabilities.Any(value => !double.IsFinite(value) || value is < 0 or > 1)
            || Math.Abs(probabilities.Sum() - 1) > 1e-9)
        {
            throw new ArgumentException("A normalized finite five-class distribution and declared class are required.");
        }
        return new(-Math.Log(Math.Max(1e-15, probabilities[label])), probabilities.Select((value, index) =>
            Math.Pow(value - (index == label ? 1 : 0), 2)).Sum());
    }
}
