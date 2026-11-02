using AlgoTrader.MachineLearning;

namespace AlgoTrader.Fundamental.Features;

public sealed record FundamentalFeatureSnapshot(string Id, string Symbol, DateTimeOffset DecisionAt,
    string Profile, string[] FeatureNames, double?[] Values, double[] AgesDays,
    FundamentalKnowledgeMode KnowledgeMode, FundamentalFactVersion[] Dependencies)
{
    public const string DebtQualificationPolicy = "SEC-BalanceSheet-DisjointDebt-v2";
    public const string DebtQualificationConcept = "DebtQualificationV2";

    public static string ComputeId(FundamentalFeatureSnapshot snapshot)
        => MlContentIdentity.Compute(snapshot with
        {
            Id = string.Empty
        });

    public bool HasQualifiedDebt()
    {
        Validate();
        var index = Array.IndexOf(FeatureNames, "DebtToAssets");
        if (index < 0)
        {
            return true;
        }
        if (!Values[index].HasValue)
        {
            return false;
        }
        return Dependencies.Any(debt => debt.Concept == "Debt" && debt.Unit == "USD" && debt.PeriodStart is null && debt.Value >= 0
            && Dependencies.Any(assets => assets.Concept == "Assets" && assets.Unit == "USD" && assets.PeriodStart is null
                && assets.Issuer == debt.Issuer && assets.PeriodEnd == debt.PeriodEnd && assets.Version == debt.Version
                && assets.Value > 0 && Values[index] == debt.Value / assets.Value)
            && Dependencies.Any(marker => marker.Concept == DebtQualificationConcept && marker.Unit == "binary"
                && marker.PeriodStart is null && marker.Value == 1 && marker.Issuer == debt.Issuer && marker.PeriodEnd == debt.PeriodEnd
                && marker.Version == debt.Version && marker.SourceHash == debt.SourceHash));
    }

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
