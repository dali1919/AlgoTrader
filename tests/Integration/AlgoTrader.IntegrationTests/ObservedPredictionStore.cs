using AlgoTrader.HostV6;
using AlgoTrader.Prediction;

namespace AlgoTrader.IntegrationTests;

// A real adapter decorator: all IO still goes to an isolated database.
public sealed class ObservedPredictionStore(IPredictionStore inner) : IPredictionStore
{
    public int BatchWrites { get; private set; }
    public int ModelWrites { get; private set; }

    public Task InitializeAsync(CancellationToken cancellationToken) => inner.InitializeAsync(cancellationToken);

    public Task<int> UpsertRowsAsync(EventFeatureRow[] rows, CancellationToken cancellationToken)
    {
        BatchWrites++;
        return inner.UpsertRowsAsync(rows, cancellationToken);
    }

    public Task<EventFeatureRow[]> GetMatureRowsAsync(string category, DateTimeOffset cutoff, CancellationToken cancellationToken) =>
        inner.GetMatureRowsAsync(category, cutoff, cancellationToken);

    public Task SaveModelAsync(ModelArtifact model, CancellationToken cancellationToken)
    {
        ModelWrites++;
        return inner.SaveModelAsync(model, cancellationToken);
    }

    public Task<ModelArtifact?> GetModelAsync(string id, CancellationToken cancellationToken) => inner.GetModelAsync(id, cancellationToken);
    public Task SaveForecastAsync(EventProbabilityForecast forecast, CancellationToken cancellationToken) => inner.SaveForecastAsync(forecast, cancellationToken);
}
