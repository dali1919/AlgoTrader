using AlgoTrader.Domain;
using AlgoTrader.Persistence;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteAnalysisInputVerifier(string connectionString) : IAnalysisInputVerifier
{
    public async Task VerifyAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var transaction = db.BeginTransaction(deferred: true);
        var proofs = new Dictionary<string, (DateTimeOffset CapturedAt, HashSet<string> Rows)>(StringComparer.Ordinal);
        var wanted = context.Inputs.Where(input => input.Family == "news-event").Select(input => input.VersionId).ToHashSet(StringComparer.Ordinal);
        foreach (var input in context.Inputs)
        {
            await NativeSourceVerifier.VerifyAsync(db, transaction, connectionString, context, input, cancellationToken, proofs, wanted);
        }
        await transaction.CommitAsync(cancellationToken);
    }
}
