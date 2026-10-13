using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface ITrainingDatasetStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveAsync(TrainingDatasetSnapshot snapshot, CancellationToken cancellationToken);
    Task<TrainingDatasetSnapshot?> GetAsync(string id, CancellationToken cancellationToken);
}
