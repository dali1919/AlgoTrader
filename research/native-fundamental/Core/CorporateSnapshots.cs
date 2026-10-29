using AlgoTrader.Fundamental.Features;

namespace NativeFundamental;

public static class CorporateSnapshots
{
    public static string[] Names { get; } = ["RevenueYoY", "OperatingMargin", "CfoToAssets", "DebtToAssets", "Accruals",
        "MarginChangeYoY", "NetMargin", "NetIncomeYoY", "AssetsGrowthYoY"];

    public static FundamentalFeatureSnapshot[] Build(string symbol, string issuer, DateTimeOffset[] decisions, FundamentalFactVersion[] facts)
    {
        var index = new FundamentalAsOfIndex(facts, FundamentalKnowledgeMode.HistoricalReconstruction);
        var builder = new CorporateFeatureBuilder();
        return decisions.Select(decision =>
        {
            var snapshot = builder.Build(symbol, issuer, decision, index.Read(issuer, decision), FundamentalKnowledgeMode.HistoricalReconstruction, 180);
            snapshot.Validate();
            if (!snapshot.FeatureNames.SequenceEqual(Names))
            {
                throw new InvalidDataException("Corporate schema differs from the registered nine factors.");
            }
            return snapshot;
        }).ToArray();
    }
}
