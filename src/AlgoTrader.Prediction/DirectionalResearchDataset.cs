using AlgoTrader.Domain;

namespace AlgoTrader.Prediction;

public static class DirectionalResearchDataset
{
    public static DirectionalResearchRow[] Build(ResearchBaselineSeries series, DirectionalResearchProtocol protocol)
    {
        DirectionalResearchIntegrity.Validate(protocol);
        var original = ResearchBaselineDatasetBuilder.Build(series, new(
            HorizonSessions: protocol.HorizonSessions, LookbackSessions: protocol.LookbackSessions));
        var rows = new List<DirectionalResearchRow>();
        for (var index = protocol.LookbackSessions; index < series.Points.Length; index++)
        {
            var current = series.Points[index];
            var basic = original.Observations[index - protocol.LookbackSessions].Values;
            var trend = Math.Log(current.GrossWealth / series.Points[index - protocol.TrendSessions].GrossWealth);
            var average = series.Points.Skip(index - protocol.TrendSessions + 1).Take(protocol.TrendSessions)
                .Average(point => point.GrossWealth);
            // Keep the neutral band centred on today's level; trend changes width, not direction.
            var halfWidth = Math.Max(Math.Log(1 + protocol.MinimumMove),
                protocol.VolatilityMultiplier * basic[2] * Math.Sqrt(protocol.HorizonSessions)
                + protocol.TrendMultiplier * Math.Abs(trend) * protocol.HorizonSessions / protocol.TrendSessions);
            double[] features = [.. basic, trend, current.GrossWealth / average - 1, halfWidth];
            var lower = current.GrossWealth * Math.Exp(-halfWidth);
            var upper = current.GrossWealth * Math.Exp(halfWidth);
            if (features.Any(value => !double.IsFinite(value)) || !double.IsFinite(upper) || lower <= 0)
            {
                throw new ArgumentException("Directional features and price-relative bounds must be finite.");
            }
            var mature = index + protocol.HorizonSessions < series.Points.Length;
            var end = mature ? series.Points[index + protocol.HorizonSessions] : null;
            double? forward = end is null ? null : Math.Log(end.GrossWealth / current.GrossWealth);
            rows.Add(new(series.Symbol, current.DecisionAtUtc, current.GrossWealth, lower, upper, halfWidth,
                features, end?.DecisionAtUtc, forward, forward.HasValue ? Classify(forward.Value, halfWidth) : null));
        }
        return rows.ToArray();
    }

    public static MarketDirection Classify(double logReturn, double logHalfWidth)
    {
        if (!double.IsFinite(logReturn) || !double.IsFinite(logHalfWidth) || logHalfWidth <= 0)
        {
            throw new ArgumentException("A finite return and positive finite neutral band are required.");
        }
        if (logReturn < -logHalfWidth)
        {
            return MarketDirection.Down;
        }
        return logReturn > logHalfWidth ? MarketDirection.Up : MarketDirection.Stable;
    }
}
