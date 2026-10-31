using AlgoTrader.Technical.ML;

namespace ScopeStudy;

public static class StudyTarget
{
    public static TechnicalTrendProtocol Resolve(string name) => name == "MediumRelativeSPY"
        ? new(name, 63, [-.15, -.05, .05, .15], "BenchmarkExcessReturn", "SPY", 20, 20)
        : TechnicalTrendProtocol.Defaults().Single(item => item.Name == name && item.Name != "Short");

    public static void ValidateRows(TechnicalTrendProtocol target, PreparedRow[] rows)
    {
        target.Validate();
        if (target.TargetKind == "BenchmarkExcessReturn" && rows.Any(row =>
            row.ForwardReturn.HasValue && (!row.AssetNetReturn.HasValue || !row.BenchmarkReturn.HasValue
                || !double.IsFinite(row.AssetNetReturn.Value) || !double.IsFinite(row.BenchmarkReturn.Value)
                || Math.Abs(row.ForwardReturn.Value - (row.AssetNetReturn.Value - row.BenchmarkReturn.Value)) > 1e-12)
            || !row.ForwardReturn.HasValue && (row.AssetNetReturn.HasValue || row.BenchmarkReturn.HasValue)))
        {
            throw new ArgumentException("Relative outcomes require both finite net-return legs; unobserved targets remain missing.");
        }
    }
}
