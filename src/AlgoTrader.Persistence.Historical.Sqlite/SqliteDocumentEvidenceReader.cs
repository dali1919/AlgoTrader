using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteDocumentEvidenceReader(string connection) : IDocumentEvidenceReader
{
    public async Task<FrozenDocumentEvidence?> TryResolveAsync(EvidenceExcerptRequest reference, DateTimeOffset reviewedAt, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connection) { Mode = SqliteOpenMode.ReadOnly }.ToString());
        await db.OpenAsync(cancellationToken);
        HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
        await using var transaction = db.BeginTransaction(deferred: true);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        return await SqliteEventEvidenceStore.TryResolveAsync(command, reference, reviewedAt, cancellationToken);
    }
}
