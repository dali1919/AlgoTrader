using Microsoft.EntityFrameworkCore;

namespace AlgoTrader.Infrastructure;

public static class DatabaseBootstrap
{
    // Baseline bootstrap also repairs databases in which auxiliary tables predate EF tables.
    // Future schema changes require explicit migrations; no existing table is dropped or rewritten.
    public static async Task InitializeAsync(TradingDbContext db, CancellationToken cancellationToken)
    {
        var script = db.Database.GenerateCreateScript()
            .Replace("CREATE TABLE ", "CREATE TABLE IF NOT EXISTS ", StringComparison.Ordinal)
            .Replace("CREATE UNIQUE INDEX ", "CREATE UNIQUE INDEX IF NOT EXISTS ", StringComparison.Ordinal)
            .Replace("CREATE INDEX ", "CREATE INDEX IF NOT EXISTS ", StringComparison.Ordinal);

        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await db.Database.ExecuteSqlRawAsync(script, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        await EnsureMarketBarProviderColumnAsync(db, cancellationToken);

        // Specialist Risk initialization also uses this bootstrap, without the legacy trading initializer.
        // WAL keeps committed snapshots readable during writes; retain SQLite's FULL durability setting.
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);
    }

    private static async Task EnsureMarketBarProviderColumnAsync(
        TradingDbContext db,
        CancellationToken cancellationToken)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var connection = db.Database.GetDbConnection();
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA table_info('MarketBars');";

            var providerColumnExists = false;
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    if (string.Equals(reader.GetString(1), "Provider", StringComparison.OrdinalIgnoreCase))
                    {
                        providerColumnExists = true;
                        break;
                    }
                }
            }

            if (!providerColumnExists)
            {
                await using var alter = connection.CreateCommand();
                alter.CommandText = """
                    ALTER TABLE MarketBars
                    ADD COLUMN Provider TEXT NOT NULL DEFAULT 'Unknown';
                    """;
                await alter.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
