namespace AlgoTrader.Technical.ML;

public sealed class TechnicalTrendAnalysisService(ITechnicalTrendPredictor predictor)
{
    public TechnicalTrendForecast Analyze(TechnicalTrendModel[] models, TechnicalMlSeries series, DateTimeOffset asOf)
        => Analyze(new TechnicalTrendModelSet(TechnicalTrendProtocol.Defaults(), models), series, asOf);

    public TechnicalTrendForecast Analyze(TechnicalTrendModelSet modelSet, TechnicalMlSeries series, DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(modelSet);
        var models = modelSet.Models;
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(series);
        if (models.Any(model => model is null || model.Protocol is null))
        {
            throw new ArgumentException("Intact horizon artifacts are required.");
        }
        var protocols = TechnicalTrendProtocol.ValidateHorizons(modelSet.Horizons);
        if (models.Length != protocols.Length || models.Select(model => model.Protocol.Name).Distinct(StringComparer.Ordinal).Count() != models.Length
            || protocols.Any(protocol => !models.Any(model => model.Protocol.Name == protocol.Name
                && AlgoTrader.MachineLearning.MlContentIdentity.Compute(model.Protocol.Freeze())
                    == AlgoTrader.MachineLearning.MlContentIdentity.Compute(protocol.Freeze()))))
        {
            throw new ArgumentException("Every declared horizon requires exactly one matching model artifact.");
        }
        if (series.Currency != protocols[0].Currency || asOf > DateTimeOffset.UtcNow
            || protocols.Any(protocol => series.Symbol == protocol.BenchmarkSymbol))
        {
            throw new ArgumentException("The forecast currency must match and its decision must already be available.");
        }
        var prefix = series with
        {
            Bars = series.Bars.Where(bar => bar.AvailableAt <= asOf).ToArray()
        };
        var frames = TechnicalFeatureBuilder.Build(prefix);
        if (frames.Length == 0 || frames[^1].AsOf != asOf)
        {
            throw new ArgumentException("A fully observed feature window at the exact common decision is required.");
        }
        var frame = frames[^1];
        var row = new TechnicalMlRow(series.Symbol, asOf, frame.Features, null, null, null, SourceSha256: frame.SourceSha256);
        var forecasts = protocols.Select(protocol =>
        {
            var model = models.Single(value => value.Protocol.Name == protocol.Name);
            var values = predictor.PredictMany(model, [row])[0];
            return new TechnicalTrendHorizonForecast(protocol.Name, protocol.HorizonSessions, protocol.TargetId,
                protocol.TargetKind, protocol.BenchmarkSymbol, protocol.RoundTripCostBps, protocol.BenchmarkCostBps,
                model.Id, protocol.Boundaries.ToArray(), protocol.BoundaryRule,
                model.CalibrationKnowledgeThrough,
                Enumerable.Range(0, protocol.ClassNames.Count).ToDictionary(label => protocol.ClassNames[label], label => values[label]),
                model.Selection?.Mode ?? (protocol.CalibrationOptions.Enabled ? "Calibrated" : "Raw"),
                model.Selection?.Reason ?? "LegacyIndependentCalibration");
        }).ToArray();
        return new(series.Symbol, asOf, series.Currency, series.PriceConvention, "NotEstablished", TechnicalMarketContext.Describe(frame), forecasts);
    }
}

