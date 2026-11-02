using AlgoTrader.Fundamental.Features;

namespace NativeFundamental;

public sealed record CorporateTransform(double[] Medians, double[] Lower, double[] Upper, int[] Observed)
{
    public static CorporateTransform Fit(FundamentalFeatureSnapshot[] rows)
    {
        if (rows.Length == 0)
        {
            throw new ArgumentException("Training corporate snapshots are required.");
        }
        foreach (var row in rows)
        {
            if (!row.HasQualifiedDebt())
            {
                throw new ArgumentException("Unqualified debt cannot enter a corporate transform.");
            }
        }
        var median = new double[9];
        var lower = new double[9];
        var upper = new double[9];
        var observed = new int[9];
        for (var column = 0; column < 9; column++)
        {
            var values = rows.Select(row => row.Values[column]).Where(value => value.HasValue).Select(value => value!.Value).Order().ToArray();
            observed[column] = values.Length;
            if (values.Length != 0)
            {
                median[column] = values[values.Length / 2];
                lower[column] = values[(int)((values.Length - 1) * .01)];
                upper[column] = values[(int)((values.Length - 1) * .99)];
            }
        }
        return new(median, lower, upper, observed);
    }

    public float[] Apply(FundamentalFeatureSnapshot snapshot)
    {
        if (!snapshot.HasQualifiedDebt())
        {
            throw new ArgumentException("Unqualified debt cannot be imputed at inference.");
        }
        if (!snapshot.FeatureNames.SequenceEqual(CorporateSnapshots.Names) || Medians.Length != 9 || Lower.Length != 9 || Upper.Length != 9)
        {
            throw new ArgumentException("A compatible frozen corporate transform is required.");
        }
        var values = Enumerable.Range(0, 9).Select(index => (float)Math.Clamp(snapshot.Values[index] ?? Medians[index], Lower[index], Upper[index]));
        var flags = snapshot.Values.Select(value => value.HasValue ? 1f : 0f);
        var ages = snapshot.AgesDays.Select(age => (float)Math.Min(365, age) / 365f);
        var result = values.Concat(flags).Concat(ages).ToArray();
        if (result.Any(value => !float.IsFinite(value)))
        {
            throw new InvalidDataException("Transformed corporate features must remain finite.");
        }
        return result;
    }
}
