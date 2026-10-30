namespace ScopeStudy;

public sealed record CompleteCorporateTransform(double[] Lower, double[] Upper)
{
    public static CompleteCorporateTransform Fit(PreparedRow[] training)
    {
        StudyAdmission.Validate(training);
        var lower = new double[9];
        var upper = new double[9];
        for (var column = 0; column < 9; column++)
        {
            var sorted = training.Select(row => row.Fundamental[column]).Order().ToArray();
            lower[column] = sorted[(int)((sorted.Length - 1) * .01)];
            upper[column] = sorted[(int)((sorted.Length - 1) * .99)];
        }
        return new(lower, upper);
    }

    public float[] Apply(double[] values)
    {
        if (values.Length != 9 || values.Any(value => !double.IsFinite(value)) || Lower.Length != 9 || Upper.Length != 9)
        {
            throw new ArgumentException("Nine complete finite corporate ratios and frozen fitting bounds are required.");
        }
        var result = values.Select((value, index) => (float)Math.Clamp(value, Lower[index], Upper[index])).ToArray();
        if (result.Any(value => !float.IsFinite(value)))
        {
            throw new ArgumentException("Clipped corporate ratios must fit in a finite native feature.");
        }
        return result;
    }
}
