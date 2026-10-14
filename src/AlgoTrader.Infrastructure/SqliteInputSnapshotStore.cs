using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteInputSnapshotStore : IInputSnapshotStore
{
    public SqliteInputSnapshotStore(string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
    }
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<VerifiedInputSnapshot> FreezeAsync(AnalysisContext context, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Verified source snapshots are not implemented.");
    public Task<VerifiedInputSnapshot?> ReadAsync(string id, CancellationToken cancellationToken) => Task.FromResult<VerifiedInputSnapshot?>(null);
}
