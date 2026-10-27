using AlgoTrader.Technical.ML;

namespace AlgoTrader.Fundamental.Research;

/// <summary>Scoped research checks; this does not certify external vendor accuracy.</summary>
public sealed record StudyDataCertificate(string Status, string MarketSha256, string SourceManifestSha256,
    string KnowledgeMode, int Instruments, int Snapshots, Dictionary<string, int> VerifiedLabels, string[] Limitations)
{
    public static int VerifyLabels(TechnicalMlSeries series, TechnicalTrendProtocol protocol,
        TechnicalMlRow[] rows, DateTimeOffset? observationStart, DateTimeOffset cutoff)
    {
        protocol.Validate();
        if (protocol.TargetKind != "AbsoluteNetReturn" || series.Currency != protocol.Currency
            || rows.GroupBy(row => row.AsOf).Any(group => group.Count() != 1))
        {
            throw new InvalidDataException("Unique absolute-return observations in the declared currency are required.");
        }
        var indexed = rows.ToDictionary(row => row.AsOf);
        var checkedRows = 0;
        // Independent label arithmetic from raw sessions, not a second call to the dataset builder.
        for (var decision = 219; decision + protocol.HorizonSessions < series.Bars.Length; decision++)
        {
            var asOf = series.Bars[decision].AvailableAt;
            var exit = series.Bars[decision + protocol.HorizonSessions];
            if (observationStart.HasValue && asOf < observationStart.Value || exit.AvailableAt > cutoff)
            {
                continue;
            }
            var entry = series.Bars[decision + 1];
            var expected = (exit.Close * (10000 - protocol.RoundTripCostBps) - entry.Open * 10000) / (entry.Open * 10000);
            if (!indexed.TryGetValue(asOf, out var row) || row.Symbol != series.Symbol
                || row.LabelEndAt != exit.AvailableAt || row.LabelEndAt <= row.AsOf
                || !row.ForwardReturn.HasValue || !double.IsFinite(row.ForwardReturn.Value)
                || Math.Abs(row.ForwardReturn.Value - expected) > 1e-12
                || !row.AssetNetReturn.HasValue || Math.Abs(row.AssetNetReturn.Value - expected) > 1e-12
                || row.BenchmarkReturn.HasValue || row.Features.Any(value => !float.IsFinite(value)))
            {
                throw new InvalidDataException("Independent session-based label, maturity or completeness verification failed.");
            }
            checkedRows++;
        }
        if (checkedRows != rows.Length)
        {
            throw new InvalidDataException("Unexpected observations outside the declared label and date contract.");
        }
        return checkedRows;
    }
}
