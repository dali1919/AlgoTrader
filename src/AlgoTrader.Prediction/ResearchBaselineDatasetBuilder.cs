using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

public static class ResearchBaselineDatasetBuilder
{
    public static TrainingDatasetSnapshot Build(ResearchBaselineSeries series, ResearchBaselineProtocol protocol)
    {
        ResearchBaselineIntegrity.Validate(protocol);
        ArgumentNullException.ThrowIfNull(series);
        if (new[] { series.Symbol, series.InstrumentId, series.CatalogVersionId, series.CalendarId }.Any(string.IsNullOrWhiteSpace)
            || series.SourceSha256 is not { Length: 64 } || !series.SourceSha256.All(Uri.IsHexDigit)
            || series.Points is null || series.Points.Length <= protocol.LookbackSessions + protocol.HorizonSessions
            || series.Points.Length > 5000)
        {
            throw new ArgumentException("A bounded, source-bound research series with enough warmup is required.");
        }
        var points = series.Points;
        for (var index = 0; index < points.Length; index++)
        {
            var point = points[index];
            if (point is null || !double.IsFinite(point.GrossWealth) || point.GrossWealth <= 0
                || DateOnly.FromDateTime(point.DecisionAtUtc.UtcDateTime) != point.Session
                || index > 0 && (point.Session <= points[index - 1].Session
                    || point.DecisionAtUtc <= points[index - 1].DecisionAtUtc))
            {
                throw new ArgumentException("Research sessions must be positive, finite, unique and chronological.");
            }
        }
        var observations = new List<TrainingFeatureObservation>();
        var labels = new List<TrainingOutcomeLabel>();
        for (var index = protocol.LookbackSessions; index < points.Length; index++)
        {
            var returns = Enumerable.Range(index - protocol.LookbackSessions + 1, protocol.LookbackSessions)
                .Select(i => Math.Log(points[i].GrossWealth / points[i - 1].GrossWealth)).ToArray();
            var mean = returns.Average();
            var volatility = Math.Sqrt(returns.Average(value => Math.Pow(value - mean, 2)));
            var maximum = points.Skip(index - protocol.LookbackSessions).Take(protocol.LookbackSessions + 1)
                .Max(point => point.GrossWealth);
            observations.Add(new(series.Symbol, points[index].DecisionAtUtc, points[index].DecisionAtUtc,
                [returns[^1], returns.TakeLast(5).Sum(), volatility, points[index].GrossWealth / maximum - 1]));
            if (index + protocol.HorizonSessions >= points.Length)
            {
                continue;
            }
            var median = Median(returns);
            var scale = Math.Max(1.4826 * Median(returns.Select(value => Math.Abs(value - median)).ToArray()), 0.0001);
            var outcome = Enumerable.Range(index + 1, protocol.HorizonSessions).Any(i =>
                (Math.Log(points[i].GrossWealth / points[i - 1].GrossWealth) - median) / scale <= -protocol.ShockThreshold);
            var end = points[index + protocol.HorizonSessions];
            labels.Add(new(series.Symbol, points[index].DecisionAtUtc, end.DecisionAtUtc, end.DecisionAtUtc,
                outcome, Math.Log(end.GrossWealth / points[index].GrossWealth)));
        }
        var snapshot = TrainingDatasetIntegrity.Canonicalize(new("pending", series.CatalogVersionId, series.InstrumentId,
            "market-downside-reconstruction", new($"lot6-market-four-{protocol.LookbackSessions}-v1", ["return1", "return5", "volatility", "drawdown"],
                $"Trailing gross-wealth features; lookback={protocol.LookbackSessions} sessions; historical reconstruction."),
            new(FormattableString.Invariant($"lot6-shock-{protocol.ShockThreshold:R}-{protocol.HorizonSessions}-sessions-v1"), protocol.HorizonSessions,
                FormattableString.Invariant($"Any downside robust z <= -{protocol.ShockThreshold:R} over {protocol.HorizonSessions} observed sessions; frozen trailing MAD."),
                "TradingSessions"),
            observations.ToArray(), labels.ToArray()));
        return snapshot with
        {
            Id = ResearchBaselineIntegrity.Hash(new
            {
                series.SourceSha256,
                protocol,
                Snapshot = snapshot
            })
        };
    }

    private static double Median(double[] values)
    {
        var sorted = values.Order().ToArray();
        return sorted.Length % 2 == 0 ? (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2 : sorted[sorted.Length / 2];
    }
}
