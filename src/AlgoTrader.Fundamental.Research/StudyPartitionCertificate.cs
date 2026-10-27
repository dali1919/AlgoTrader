using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.Fundamental.Research;

public sealed record StudyPartitionCertificate(DateTimeOffset CalibrationStart, DateTimeOffset FitThrough,
    int TrainingRows, int CalibrationRows, string TrainingSha256, string CalibrationSha256)
{
    public static StudyPartitionCertificate Create(TechnicalMlRow[] training, TechnicalMlRow[] calibration,
        string[] developmentSymbols, DateTimeOffset calibrationStart, DateTimeOffset fitThrough)
    {
        var all = training.Concat(calibration).ToArray();
        if (calibrationStart >= fitThrough || all.Any(row => !developmentSymbols.Contains(row.Symbol)
                || !row.LabelEndAt.HasValue || row.LabelEndAt <= row.AsOf || !row.ForwardReturn.HasValue)
            || all.GroupBy(row => (row.Symbol, row.AsOf)).Any(group => group.Count() > 1)
            || training.Any(row => row.LabelEndAt >= calibrationStart)
            || calibration.Any(row => row.AsOf < calibrationStart || row.LabelEndAt >= fitThrough))
        {
            throw new InvalidDataException("Disjoint, development-only, mature fitting and calibration partitions are required.");
        }
        string Digest(TechnicalMlRow[] rows) => MlContentIdentity.Compute(rows.OrderBy(row => row.AsOf)
            .ThenBy(row => row.Symbol, StringComparer.Ordinal).Select(row => new
            {
                row.Symbol,
                row.AsOf,
                row.LabelEndAt,
                row.ForwardReturn,
                row.SourceSha256
            }).ToArray());
        return new(calibrationStart, fitThrough, training.Length, calibration.Length, Digest(training), Digest(calibration));
    }
}
