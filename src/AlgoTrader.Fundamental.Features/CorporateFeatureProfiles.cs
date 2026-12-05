namespace AlgoTrader.Fundamental.Features;

public static class CorporateFeatureProfiles
{
    public const string Nine = "Corporate-Compact-v2";
    public const string Eight = "Corporate-NonDebt-P8-v1";

    private static readonly string[] NineNames = ["RevenueYoY", "OperatingMargin", "CfoToAssets", "DebtToAssets", "Accruals",
        "MarginChangeYoY", "NetMargin", "NetIncomeYoY", "AssetsGrowthYoY"];
    private static readonly string[] EightNames = NineNames.Where(name => name != "DebtToAssets").ToArray();

    public static IReadOnlyList<string> Names(string profile) => profile switch
    {
        Nine => Array.AsReadOnly(NineNames),
        Eight => Array.AsReadOnly(EightNames),
        _ => throw new ArgumentException("Unknown corporate profile.", nameof(profile))
    };

    public static FundamentalFeatureSnapshot ProjectEight(FundamentalFeatureSnapshot snapshot)
    {
        snapshot.Validate();
        if (snapshot.Profile != Nine || !snapshot.FeatureNames.SequenceEqual(NineNames))
        {
            throw new ArgumentException("P8 projection requires the original canonical nine-factor snapshot.");
        }
        var indices = Enumerable.Range(0, NineNames.Length).Where(index => index != 3).ToArray();
        var projected = snapshot with
        {
            Profile = Eight,
            FeatureNames = EightNames.ToArray(),
            Values = indices.Select(index => snapshot.Values[index]).ToArray(),
            AgesDays = indices.Select(index => snapshot.AgesDays[index]).ToArray(),
            Dependencies = snapshot.Dependencies.Where(fact => fact.Concept is not ("Debt" or FundamentalFeatureSnapshot.DebtQualificationConcept)).ToArray()
        };
        return projected with
        {
            Id = FundamentalFeatureSnapshot.ComputeId(projected)
        };
    }

    public static bool IsCompleteEight(FundamentalFeatureSnapshot snapshot) => snapshot.Profile == Eight
        && snapshot.FeatureNames.SequenceEqual(EightNames) && snapshot.Values.Length == EightNames.Length
        && snapshot.Values.All(value => value.HasValue && double.IsFinite(value.Value));
}
