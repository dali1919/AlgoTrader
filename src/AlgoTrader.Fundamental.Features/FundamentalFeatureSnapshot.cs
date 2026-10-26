using AlgoTrader.MachineLearning;

namespace AlgoTrader.Fundamental.Features;

public sealed record FundamentalFeatureSnapshot(string Id, string Symbol, DateTimeOffset DecisionAt,
    string Profile, string[] FeatureNames, double?[] Values, double[] AgesDays,
    FundamentalKnowledgeMode KnowledgeMode, FundamentalFactVersion[] Dependencies)
{
    public static string ComputeId(FundamentalFeatureSnapshot snapshot)
        => MlContentIdentity.Compute(snapshot with
        {
            Id = string.Empty
        });

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Symbol) || string.IsNullOrWhiteSpace(Profile)
            || FeatureNames is null || Values is null || AgesDays is null || Dependencies is null
            || FeatureNames.Length == 0 || Values.Length != FeatureNames.Length || AgesDays.Length != Values.Length
            || FeatureNames.Any(string.IsNullOrWhiteSpace) || FeatureNames.Distinct().Count() != FeatureNames.Length
            || Values.Any(value => value.HasValue && !double.IsFinite(value.Value))
            || AgesDays.Any(age => !double.IsFinite(age) || age < 0)
            || Dependencies.Any(fact => fact.AvailableFrom >= DecisionAt
                || KnowledgeMode == FundamentalKnowledgeMode.StrictObservedAsOf && fact.FirstObservedAt >= DecisionAt)
            || Id != ComputeId(this) || !Enum.IsDefined(KnowledgeMode))
        {
            throw new ArgumentException("Intact, finite as-of feature snapshots are required.");
        }
    }
}
