using System.Collections.Concurrent;
using AlgoTrader.Ensemble.ML;

namespace AlgoTrader.Aggregation;

public sealed class MetaAggregationRunner(MetaAggregationOptions options, MetaAggregationStoreFactory stores, TimeProvider clock)
{
    private readonly ConcurrentDictionary<string, Lazy<LightGbmMetaPredictor>> _models = new(StringComparer.Ordinal);

    public object Configuration => new
    {
        options.Enabled,
        options.MaximumSnapshotAgeDays,
        Engine = LightGbmMetaModel.Engine,
        ModelSelection = "ExplicitPromotedResearchRegistryPerTarget",
        MissingFundamental = "TechnicalOnlyMissingFundamental",
        Output = "OrderedFutureReturnClassProbabilities"
    };

    public async Task<MetaAggregationForecast> RunAsync(MetaAggregationRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options.Validate();
        if (!options.Enabled)
        {
            throw new InvalidOperationException("LightGBM aggregation is disabled. Enable Agents:Aggregation:ML:Enabled explicitly.");
        }
        if (string.IsNullOrWhiteSpace(request.SnapshotId))
        {
            throw new ArgumentException("A persisted snapshot identity is required; caller-supplied score vectors are not accepted.");
        }
        var now = clock.GetUtcNow();
        var store = stores.Create(request.TargetId);
        await store.InitializeAsync(cancellationToken);
        var registry = await store.ReadRegistryAsync(cancellationToken);
        if (registry.CurrentId is null)
        {
            throw new InvalidOperationException("No explicitly promoted meta-model exists for this target; candidates are never activated automatically.");
        }
        var model = await new LightGbmMetaRepository(store).ReadAsync(registry.CurrentId, cancellationToken)
            ?? throw new InvalidDataException("The promoted meta-model is absent.");
        if (!options.AllowHistoricalContextModels && model.Options.ContextKnowledgeMode != "StrictObservedAsOf")
        {
            throw new InvalidOperationException("Historical context reconstruction models require explicit research opt-in.");
        }
        if (model.TargetId != request.TargetId)
        {
            throw new InvalidDataException("The promoted model belongs to a different target.");
        }
        var snapshot = await store.ReadFeaturesAsync(request.SnapshotId, now, cancellationToken)
            ?? throw new KeyNotFoundException("A verified feature snapshot available at inference time is required.");
        if (snapshot.AsOf > now || snapshot.RecordedAt > now || now - snapshot.AsOf > TimeSpan.FromDays(options.MaximumSnapshotAgeDays))
        {
            throw new ArgumentException("The feature snapshot is stale or unavailable at actual inference time.");
        }
        if (_models.Count >= 8 && !_models.ContainsKey(registry.CurrentId))
        {
            _models.Clear();
        }
        var predictor = _models.GetOrAdd(registry.CurrentId, _ => new Lazy<LightGbmMetaPredictor>(() => new(model))).Value;
        var prediction = predictor.Predict(snapshot);
        if ((await store.ReadRegistryAsync(cancellationToken)).CurrentId != registry.CurrentId)
        {
            throw new InvalidOperationException("The promoted model changed during inference; retry with the new registry lease.");
        }
        var technicalProfile = model.Options.TechnicalTarget ?? new MetaTargetDefinition(model.TargetId, model.HorizonSessions, model.Currency, model.ClassOrder);
        var fundamentalProfile = model.Options.FundamentalTarget ?? technicalProfile;
        var missingContext = new List<string>();
        var offset = technicalProfile.ClassOrder.Length + fundamentalProfile.ClassOrder.Length + 1;
        foreach (var definition in model.Options.ContextFeatures)
        {
            if (snapshot.Values[offset + 1] == 0)
            {
                missingContext.Add(definition.Name);
            }
            offset += 2;
        }
        foreach (var definition in model.Options.CategoryFeatures)
        {
            if (snapshot.Values[offset + definition.AllowedValues.Length] == 0)
            {
                missingContext.Add(definition.Name);
            }
            offset += definition.AllowedValues.Length + 1;
        }
        return new(snapshot.Symbol, model.TargetId, model.HorizonSessions, model.Currency, model.ClassOrder.ToArray(),
            prediction.Probabilities, prediction.Mode, model.Id, registry.CurrentId, snapshot.Id, snapshot.SourceSha256, snapshot.AsOf, now)
        {
            TechnicalTarget = technicalProfile,
            FundamentalTarget = fundamentalProfile,
            ContextFeatures = model.Options.ContextFeatures.Select(item => item.Name).Concat(model.Options.CategoryFeatures.Select(item => item.Name)).ToArray(),
            MissingContext = missingContext.ToArray(),
            ContextKnowledgeMode = model.Options.ContextKnowledgeMode
        };
    }
    public async Task<MetaAggregationBatchResult> RunManyAsync(MetaAggregationBatchRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        options.Validate();
        if (!options.Enabled)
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
