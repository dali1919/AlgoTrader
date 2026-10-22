namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlSplit(TechnicalMlRow[] Train, TechnicalMlRow[] Calibration,
    TechnicalMlRow[] Test, DateTimeOffset CalibrationStart, DateTimeOffset TestStart)
{
    public static TechnicalMlSplit Create(IEnumerable<TechnicalMlRow> source,
        DateTimeOffset calibrationStart, DateTimeOffset testStart, DateTimeOffset testEnd,
        DateTimeOffset evaluationCutoff)
    {
        if (calibrationStart >= testStart || testStart >= testEnd || testEnd > evaluationCutoff)
        {
            throw new ArgumentException("Ordered temporal partitions and evaluation cutoff are required.");
        }
        var rows = source.OrderBy(row => row.AsOf).ThenBy(row => row.Symbol, StringComparer.Ordinal).ToArray();
        if (rows.Any(row => row is null || row.Features is null || string.IsNullOrWhiteSpace(row.Symbol)))
        {
            throw new ArgumentException("Rows, feature vectors and instrument identities are required.");
        }
        if (rows.GroupBy(row => (row.Symbol, row.AsOf)).Any(group => group.Count() > 1)
            || rows.Any(row => row.Features.Length != TechnicalMlDataset.FeatureCount
                || row.Features.Any(value => !float.IsFinite(value))
                || row.Label.HasValue != row.LabelEndAt.HasValue || row.Label.HasValue != row.ForwardReturn.HasValue
                || row.LabelEndAt <= row.AsOf || row.ForwardReturn.HasValue && !double.IsFinite(row.ForwardReturn.Value)))
        {
            throw new ArgumentException("Unique finite rows and strictly future mature labels are required.");
        }
        return new(rows.Where(row => row.AsOf < calibrationStart && row.LabelEndAt < calibrationStart).ToArray(),
            rows.Where(row => row.AsOf >= calibrationStart && row.AsOf < testStart && row.LabelEndAt < testStart).ToArray(),
            rows.Where(row => row.AsOf >= testStart && row.AsOf < testEnd && row.LabelEndAt <= evaluationCutoff).ToArray(),
            calibrationStart, testStart);
    }
}
