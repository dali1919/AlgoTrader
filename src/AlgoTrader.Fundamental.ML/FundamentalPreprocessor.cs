using AlgoTrader.Fundamental.Features;

namespace AlgoTrader.Fundamental.ML;

public sealed record FundamentalPreprocessor(double[] Medians, double[] Lower, double[] Upper,
    double[] Means, double[] Scales)
{
    public static FundamentalPreprocessor Fit(FundamentalFeatureSnapshot[] rows)
    {
        if (rows.Length == 0 || rows.Any(row => !row.HasQualifiedDebt()
            || row.Profile == CorporateFeatureProfiles.Eight && !CorporateFeatureProfiles.IsCompleteEight(row))
            || rows.Any(row => row.Profile != rows[0].Profile || !row.FeatureNames.SequenceEqual(rows[0].FeatureNames)))
        {
            throw new ArgumentException("A homogeneous schema, qualified selected debt and complete P8 values are required before preprocessing.");
        }
        var count = rows[0].Values.Length;
        var median = new double[count];
        var lower = new double[count];
        var upper = new double[count];
        var means = new double[count];
        var scales = new double[count];
        for (var column = 0; column < count; column++)
        {
            var observed = rows.Select(row => row.Values[column]).Where(value => value.HasValue)
                .Select(value => value!.Value).OrderBy(value => value).ToArray();
            if (observed.Length < rows.Length * 0.8)
            {
                throw new ArgumentException("Each selected feature requires at least 80% training coverage.");
            }
            median[column] = observed[observed.Length / 2];
            lower[column] = observed[(int)((observed.Length - 1) * 0.01)];
            upper[column] = observed[(int)((observed.Length - 1) * 0.99)];
            var values = rows.Select(row => Math.Clamp(row.Values[column] ?? median[column], lower[column], upper[column])).ToArray();
            means[column] = values.Average();
            scales[column] = Math.Sqrt(values.Select(value => Math.Pow(value - means[column], 2)).Average());
            if (scales[column] < 1e-12)
            {
                scales[column] = 1;
            }
        }
        return new(median, lower, upper, means, scales);
    }

    public float[] Transform(FundamentalFeatureSnapshot row)
    {
        if (!row.HasQualifiedDebt() || row.Profile == CorporateFeatureProfiles.Eight && !CorporateFeatureProfiles.IsCompleteEight(row))
        {
            throw new ArgumentException("Selected debt must be qualified; P8 requires eight observed values without imputation.");
        }
        var result = new float[Medians.Length * 3];
        for (var index = 0; index < Medians.Length; index++)
        {
            result[index] = (float)((Math.Clamp(row.Values[index] ?? Medians[index], Lower[index], Upper[index]) - Means[index]) / Scales[index]);
            result[index + Medians.Length] = row.Values[index].HasValue ? 1 : 0;
            result[index + Medians.Length * 2] = (float)Math.Min(10, row.AgesDays[index] / 365.0);
        }
        return result;
    }
}
