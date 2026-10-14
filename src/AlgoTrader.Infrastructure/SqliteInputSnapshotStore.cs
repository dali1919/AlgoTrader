namespace AlgoTrader.Infrastructure;

public sealed class SqliteInputSnapshotStore(string connectionString)
    : SqliteSnapshotPersistence(connectionString, new SqliteAnalysisInputVerifier(connectionString))
{
}
