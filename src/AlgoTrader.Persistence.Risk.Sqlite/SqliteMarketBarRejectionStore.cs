using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.MarketData;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteMarketBarRejectionStore(string connectionString) : IMarketBarRejectionStore
{
    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        return SqliteDataModelMigration.ApplyAsync(connectionString, "market-bar-quarantine", 1,
            """
            CREATE TABLE IF NOT EXISTS market_bar_quarantine(
                payload_json TEXT NOT NULL, reason TEXT NOT NULL, observed_at TEXT NOT NULL,
                symbol TEXT NOT NULL, bar_ticks INTEGER NOT NULL, observed_ticks INTEGER NOT NULL,
                PRIMARY KEY(payload_json, reason));
            CREATE INDEX IF NOT EXISTS ix_market_quarantine ON market_bar_quarantine(symbol,bar_ticks);
            """, cancellationToken);
    }

    public async Task SaveAsync(MarketBarRejection rejection, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR IGNORE INTO market_bar_quarantine VALUES($payload,$reason,$observed,$symbol,$ticks,$observedTicks);
            DELETE FROM MarketBars WHERE Symbol=$symbol AND TimestampUtc=$timestamp AND Provider=$provider
                AND Open=$open AND High=$high AND Low=$low AND Close=$close AND Volume=$volume;
            """;
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(rejection.Bar));
        command.Parameters.AddWithValue("$reason", rejection.Reason);
        command.Parameters.AddWithValue("$observed", rejection.ObservedAtUtc.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$symbol", rejection.Bar.Symbol.ToUpperInvariant());
        command.Parameters.AddWithValue("$ticks", rejection.Bar.TimestampUtc.UtcTicks);
        command.Parameters.AddWithValue("$observedTicks", rejection.ObservedAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$timestamp", rejection.Bar.TimestampUtc.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$provider", rejection.Bar.Provider);
        command.Parameters.AddWithValue("$open", rejection.Bar.Open);
        command.Parameters.AddWithValue("$high", rejection.Bar.High);
        command.Parameters.AddWithValue("$low", rejection.Bar.Low);
        command.Parameters.AddWithValue("$close", rejection.Bar.Close);
        command.Parameters.AddWithValue("$volume", rejection.Bar.Volume);
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
