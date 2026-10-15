using AlgoTrader.Application.Ports;
using AlgoTrader.Persistence;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteInputSnapshotStoreFactory(string connectionString) : IInputSnapshotStoreFactory
{
    public IInputSnapshotStore Create(IAnalysisInputVerifier verifier) => new SqliteInputSnapshotStore(connectionString, verifier);
}
