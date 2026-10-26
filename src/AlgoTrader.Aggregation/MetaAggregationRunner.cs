namespace AlgoTrader.Aggregation;

public sealed class MetaAggregationRunner(IMetaAggregationService service, TimeProvider clock)
{
    public object Configuration => service.Configuration;

    public Task<MetaAggregationForecast> RunAsync(MetaAggregationRequest request, CancellationToken cancellationToken)
        => service.RunAsync(request, cancellationToken);

    public async Task<MetaAggregationBatchResult> RunManyAsync(MetaAggregationBatchRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        service.Settings.Validate();
        if (!service.Settings.Enabled)
        {
            throw new InvalidOperationException("LightGBM aggregation is disabled.");
        }
        if (string.IsNullOrWhiteSpace(request.Symbol) || request.Horizons is null || request.Horizons.Length is < 1 or > 8
            || request.Horizons.Any(item => item is null || string.IsNullOrWhiteSpace(item.Name) || item.Name.Length > 32 || item.HorizonSessions < 1)
            || request.Horizons.Select(item => item.Name).Distinct().Count() != request.Horizons.Length
            || request.Horizons.Select(item => item.TargetId).Distinct().Count() != request.Horizons.Length
            || request.Horizons.Select(item => item.HorizonSessions).Distinct().Count() != request.Horizons.Length)
        {
            throw new ArgumentException("A bounded explicit set of distinct named horizons and targets is required.");
        }
        var forecasts = new List<MetaAggregationHorizonResult>();
        foreach (var horizon in request.Horizons)
        {
            MetaAggregationForecast? forecast = null;
            string? reason = null;
            try
            {
                forecast = await RunAsync(new(horizon.TargetId, horizon.SnapshotId), cancellationToken);
            }
            catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException)
            {
                reason = exception.Message;
            }
            if (forecast is not null && (forecast.Symbol != request.Symbol || forecast.HorizonSessions != horizon.HorizonSessions))
            {
                throw new ArgumentException("The named horizon must preserve the model's actual instrument and session horizon.");
            }
            forecasts.Add(new(horizon.Name, horizon.HorizonSessions, forecast is null ? "Unavailable" : "Available", forecast, reason));
        }
        if (forecasts.Where(item => item.Forecast is not null).Select(item => item.Forecast!.FeatureAsOf).Distinct().Count() > 1)
        {
            throw new ArgumentException("Simultaneous horizon forecasts require a shared feature decision cutoff.");
        }
        return new(request.Symbol, clock.GetUtcNow(), forecasts.ToArray());
    }

}
