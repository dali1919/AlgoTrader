namespace ScopeStudy;

public sealed record CompleteCorporateTransform(double[] Lower, double[] Upper)
{
    public static CompleteCorporateTransform Fit(PreparedRow[] training)
    {
        StudyAdmission.Validate(training);
        var width = training[0].Fundamental.Length;
        var lower = new double[width];
        var upper = new double[width];
        for (var column = 0; column < width; column++)
        {
            var sorted = training.Select(row => row.Fundamental[column]).Order().ToArray();
            lower[column] = sorted[(int)((sorted.Length - 1) * .01)];
            upper[column] = sorted[(int)((sorted.Length - 1) * .99)];
        }
        return new(lower, upper);
    }

    public float[] Apply(double[] values)
    {
        if (Lower.Length is not (8 or 9) || values.Length != Lower.Length || Upper.Length != Lower.Length
            || values.Any(value => !double.IsFinite(value))
            || Lower.Where((value, index) => !double.IsFinite(value) || !double.IsFinite(Upper[index]) || value > Upper[index]).Any())
        {
            throw new ArgumentException("Complete finite corporate ratios matching the frozen eight- or nine-factor bounds are required.");
        }
        var result = values.Select((value, index) => (float)Math.Clamp(value, Lower[index], Upper[index])).ToArray();
        if (result.Any(value => !float.IsFinite(value)))
        {
            throw new ArgumentException("Clipped corporate ratios must fit in a finite native feature.");
        }
        return result;
    }
}
