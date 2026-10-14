using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SpecialistDocumentEvidenceResolver(string[] connections) : IDocumentEvidenceResolver
{
    public async Task<FrozenDocumentEvidence> ResolveAsync(EvidenceExcerptRequest reference, DateTimeOffset reviewedAt, CancellationToken cancellationToken)
    {
        FrozenDocumentEvidence? found = null;
        foreach (var connection in connections)
        {
            await using var db = new SqliteConnection(new SqliteConnectionStringBuilder(connection) { Mode = SqliteOpenMode.ReadOnly }.ToString());
            await db.OpenAsync(cancellationToken);
            HistoricalDocumentResearchSql.RegisterTimestampFunctions(db);
            await using var transaction = db.BeginTransaction(deferred: true);
            await using var command = db.CreateCommand();
            command.Transaction = transaction;
            var evidence = await SqliteEventEvidenceStore.TryResolveAsync(command, reference, reviewedAt, cancellationToken);
            if (evidence is not null)
            {
                if (found is not null && found != evidence)
                {
                    throw new ArgumentException("Documentary version has conflicting specialist evidence.");
                }
                found = evidence;
            }
        }
        return found ?? throw new ArgumentException("Document version is missing, incomplete or unavailable at review.");
    }
}
