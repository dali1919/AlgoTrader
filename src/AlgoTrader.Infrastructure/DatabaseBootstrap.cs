using Microsoft.EntityFrameworkCore;

namespace AlgoTrader.Infrastructure;

public static class DatabaseBootstrap
{
    // Baseline bootstrap also repairs databases in which auxiliary tables predate EF tables.
    // Future schema changes require explicit migrations; no existing table is dropped or rewritten.
    public static async Task InitializeAsync(TradingDbContext db, CancellationToken cancellationToken)
    {
        var script = db.Database.GenerateCreateScript().Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ", StringComparison.Ordinal).Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ", StringComparison.Ordinal).Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ", StringComparison.Ordinal);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(script, cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }
}
