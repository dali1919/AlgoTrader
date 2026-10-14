using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public interface IPredictionStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    // The batch must be committed atomically; a rejected row must not leave a partial dataset.
    Task<int> UpsertRowsAsync(EventFeatureRow[] rows, CancellationToken cancellationToken);
    Task<EventFeatureRow[]> GetMatureRowsAsync(string category, DateTimeOffset cutoff, CancellationToken cancellationToken);
    Task SaveModelAsync(ModelArtifact model, CancellationToken cancellationToken);
    Task<ModelArtifact?> GetModelAsync(string id, CancellationToken cancellationToken);
    Task SaveForecastAsync(EventProbabilityForecast forecast, CancellationToken cancellationToken);
}
