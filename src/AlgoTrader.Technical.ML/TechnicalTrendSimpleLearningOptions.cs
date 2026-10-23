namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendSimpleLearningOptions(int CalibrationYears = 2, int InnerFolds = 2,
    int InnerMonths = 6, int[]? Iterations = null, float[]? L2Values = null, int[]? WindowYears = null,
    int[]? Seeds = null, bool IncludeReservedPeriod = true)
{
    public int[] EffectiveIterations => Iterations ?? [100, 300, 1000];
    public int[] EffectiveSeeds => Seeds ?? [1919, 2027, 42];
    public void Validate()
    {
        if (CalibrationYears < 1 || InnerFolds < 1 || InnerMonths < 1
            || EffectiveIterations.Length == 0 || EffectiveIterations.Any(value => value < 1)
            || EffectiveSeeds.Length == 0 || EffectiveSeeds.Distinct().Count() != EffectiveSeeds.Length
            || (L2Values ?? [.001f, .01f, .1f, 1f]).Length == 0
            || (L2Values ?? [.001f, .01f, .1f, 1f]).Any(value => !float.IsFinite(value) || value <= 0)
            || (WindowYears ?? [2, 5, 0]).Length == 0 || (WindowYears ?? [2, 5, 0]).Any(value => value < 0))
        {
            throw new ArgumentException("Positive frozen iteration, window, regularization and temporal search settings are required.");
        }
    }

    public TechnicalTrendSearchScore[] Configurations() => (from years in WindowYears ?? [2, 5, 0]
                                                            from l2 in L2Values ?? [.001f, .01f, .1f, 1f]
                                                            from features in FeatureSets().Keys
                                                            select new TechnicalTrendSearchScore($"Y{years}-L{l2.ToString(System.Globalization.CultureInfo.InvariantCulture)}-{features}",
                                                                years, l2, features, 0, null, null, null)).ToArray();

    public static Dictionary<string, string[]> FeatureSets()
    {
        string[] reduced = ["return5",
            "return20",
            "return60",
            "gapSma20",
            "gapSma200",
            "rsi14",
            "atr14Relative",
            "volatility20",
            "drawdown60",
            "bollingerPosition20"];
        string[] extra = ["gapSma50",
            "slopeSma50",
            "macdRelative",
            "macdHistogramRelative",
            "adx14",
            "bollingerWidth20",
            "return1",
            "return10",
            "return120",
            "slopeSma200",
            "downsideVolatility20",
            "volatility60",
            "efficiency20",
            "overnightGap",
            "closeLocation"];
        return new()
        {
            ["Reduced10"] = reduced,
            ["Intermediate25"] = reduced.Concat(extra).ToArray(),
            ["Complete50"] = TechnicalMlDataset.FeatureNames.ToArray()
        };
    }
}
