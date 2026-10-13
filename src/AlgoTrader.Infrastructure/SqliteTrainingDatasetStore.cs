using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteTrainingDatasetStore(string connectionString) : ITrainingDatasetStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task SaveAsync(TrainingDatasetSnapshot snapshot, CancellationToken cancellationToken) =>
        throw new NotImplementedException(connectionString);

    public Task<TrainingDatasetSnapshot?> GetAsync(string id, CancellationToken cancellationToken) =>
        throw new NotImplementedException();
}
