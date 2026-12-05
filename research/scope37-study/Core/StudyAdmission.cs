using AlgoTrader.Fundamental.Sources;
using AlgoTrader.Fundamental.Features;

namespace ScopeStudy;

public static class StudyAdmission
{
    public static void Validate(PreparedRow[] rows)
    {
        if (rows.Length == 0 || rows.Select(row => row.FundamentalProfile).Distinct().Count() != 1
            || rows.Any(row => row.FundamentalProfile is not (CorporateFeatureProfiles.Nine or CorporateFeatureProfiles.Eight)
            || string.IsNullOrWhiteSpace(row.Symbol) || string.IsNullOrWhiteSpace(row.Segment)
            || string.IsNullOrWhiteSpace(row.FundamentalSnapshotAtIntervalStart) || string.IsNullOrWhiteSpace(row.SourceSha256)
            || row.AsOf.Offset != TimeSpan.Zero || row.LabelEndAt.HasValue && (row.LabelEndAt.Value.Offset != TimeSpan.Zero || row.LabelEndAt <= row.AsOf)
            || row.LabelEndAt.HasValue != row.ForwardReturn.HasValue || row.ForwardReturn.HasValue && !double.IsFinite(row.ForwardReturn.Value)
            || row.FundamentalProfile == CorporateFeatureProfiles.Nine && (row.DebtQualificationPolicy != SecDebtResolver.Policy
                || row.DebtQualificationSha256 is null || row.DebtQualificationSha256.Length != 64 || !row.DebtQualificationSha256.All(Uri.IsHexDigit))
            || row.FundamentalProfile == CorporateFeatureProfiles.Eight && (row.DebtQualificationPolicy is not null || row.DebtQualificationSha256 is not null)
            || row.Fundamental.Length != CorporateFeatureProfiles.Names(row.FundamentalProfile).Count || row.Fundamental.Any(value => !double.IsFinite(value))
            || row.Technical.Length != 50 || row.Technical.Any(value => !float.IsFinite(value))
            || row.Technical.Skip(44).Take(5).Any(value => value != 0))
            || rows.GroupBy(row => (row.Symbol, row.AsOf)).Any(group => group.Count() != 1))
        {
            throw new ArgumentException("Unique finite homogeneous P8 or debt-qualified v2 observations with price-only features, lineage and strictly future labels are required.");
        }
    }
}
