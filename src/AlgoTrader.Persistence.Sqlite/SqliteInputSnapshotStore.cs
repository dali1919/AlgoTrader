namespace AlgoTrader.Infrastructure;

public sealed class SqliteInputSnapshotStore(string connectionString, AlgoTrader.Persistence.IAnalysisInputVerifier? verifier = null)
    : SqliteSnapshotPersistence(connectionString, verifier ?? new SqliteAnalysisInputVerifier(connectionString))
{
}
