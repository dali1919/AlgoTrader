using AlgoTrader.Fundamental.Sources;

namespace ScopeStudy;

public static class StudyAdmission
{
    public static void Validate(PreparedRow[] rows)
    {
        if (rows.Length == 0 || rows.Any(row => row.FundamentalProfile != "Corporate-Compact-v2"
            || string.IsNullOrWhiteSpace(row.Symbol) || string.IsNullOrWhiteSpace(row.Segment)
            || string.IsNullOrWhiteSpace(row.FundamentalSnapshotAtIntervalStart) || string.IsNullOrWhiteSpace(row.SourceSha256)
            || row.AsOf.Offset != TimeSpan.Zero || row.LabelEndAt.HasValue && (row.LabelEndAt.Value.Offset != TimeSpan.Zero || row.LabelEndAt <= row.AsOf)
            || row.LabelEndAt.HasValue != row.ForwardReturn.HasValue || row.ForwardReturn.HasValue && !double.IsFinite(row.ForwardReturn.Value)
            || row.DebtQualificationPolicy != SecDebtResolver.Policy
            || row.DebtQualificationSha256 is null || row.DebtQualificationSha256.Length != 64 || !row.DebtQualificationSha256.All(Uri.IsHexDigit)
            || row.Fundamental.Length != 9 || row.Fundamental.Any(value => !double.IsFinite(value))
            || row.Technical.Length != 50 || row.Technical.Any(value => !float.IsFinite(value))
            || row.Technical.Skip(44).Take(5).Any(value => value != 0))
            || rows.GroupBy(row => (row.Symbol, row.AsOf)).Any(group => group.Count() != 1))
        {
            throw new ArgumentException("Unique finite v2 observations with price-only features, lineage and strictly future labels are required.");
        }
    }
}
