using System.Globalization;
using AlgoTrader.Application.Ports;
using AlgoTrader.HistoricalIntelligence;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteHistoricalStore(string connectionString) : IHistoricalStore
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        var cmd = db.CreateCommand();
        cmd.CommandText = SqliteHistoricalStatements.InitializeSchemaSql;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        await EnsureHistoricalBarProviderColumnAsync(db, cancellationToken);
    }

    private static async Task EnsureHistoricalBarProviderColumnAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = SqliteHistoricalStatements.GetHistoricalBarColumnsSql;

        var providerColumnExists = false;
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                if (string.Equals(reader.GetString(1), "provider", StringComparison.OrdinalIgnoreCase))
                {
                    providerColumnExists = true;
                    break;
                }
            }
        }

        if (!providerColumnExists)
        {
            await using var alter = connection.CreateCommand();
            alter.CommandText = SqliteHistoricalStatements.AddHistoricalBarProviderColumnSql;
            await alter.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public async Task UpsertEventAsync(HistoricalEvent e, CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        var cmd = db.CreateCommand();
        cmd.CommandText = SqliteHistoricalStatements.UpsertEventSql;
        cmd.Parameters.AddWithValue("$id", e.Id);
        cmd.Parameters.AddWithValue("$cat", e.Category);
        cmd.Parameters.AddWithValue("$region", e.Region);
        cmd.Parameters.AddWithValue("$occurred", e.OccurredAt.ToString("O"));
        cmd.Parameters.AddWithValue("$known", e.FirstKnownAt.ToString("O"));
        cmd.Parameters.AddWithValue("$severity", e.Severity);
        cmd.Parameters.AddWithValue("$surprise", (object?)e.Surprise ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$url", e.SourceUrl);
        cmd.Parameters.AddWithValue("$desc", e.Description);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public Task UpsertBarsAsync(
        IEnumerable<HistoricalBar> bars,
        CancellationToken cancellationToken = default)
    {
        return PersistBarsAsync(bars, insertOnly: false, cancellationToken);
    }

    public Task<int> InsertMissingBarsAsync(
        IEnumerable<HistoricalBar> bars,
        CancellationToken cancellationToken = default)
    {
        return PersistBarsAsync(bars, insertOnly: true, cancellationToken);
    }

    public async Task<int> QuarantineBarsAsync(IEnumerable<HistoricalBar> bars, string reason, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        var removed = 0;
        foreach (var bar in bars)
        {
            await using var command = db.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                INSERT OR IGNORE INTO historical_bar_quarantine VALUES($payload,$reason,$observed);
                """;
            command.Parameters.AddWithValue("$payload", System.Text.Json.JsonSerializer.Serialize(bar));
            command.Parameters.AddWithValue("$reason", reason);
            command.Parameters.AddWithValue("$observed", DateTimeOffset.UtcNow.ToString("O"));
            command.Parameters.AddWithValue("$symbol", bar.Symbol);
            command.Parameters.AddWithValue("$timestamp", bar.Timestamp.ToString("O"));
            command.Parameters.AddWithValue("$close", bar.Close);
            command.Parameters.AddWithValue("$provider", bar.Provider);
            await command.ExecuteNonQueryAsync(cancellationToken);
            command.CommandText = "DELETE FROM historical_bars WHERE symbol=$symbol AND ts=$timestamp AND close=$close AND provider=$provider";
            removed += await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return removed;
    }

    private async Task<int> PersistBarsAsync(
        IEnumerable<HistoricalBar> bars,
        bool insertOnly,
        CancellationToken cancellationToken)
    {
        var barList = bars.ToArray();
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var tx = await db.BeginTransactionAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.Transaction = (SqliteTransaction)tx;
        cmd.CommandText = insertOnly
            ? SqliteHistoricalStatements.InsertMissingBarsSql
            : SqliteHistoricalStatements.UpsertBarsSql;

        var symbolParameter = cmd.Parameters.Add("$symbol", SqliteType.Text);
        var timestampParameter = cmd.Parameters.Add("$timestamp", SqliteType.Text);
        var closeParameter = cmd.Parameters.Add("$close", SqliteType.Real);
        var providerParameter = cmd.Parameters.Add("$provider", SqliteType.Text);
        cmd.Prepare();

        var affectedRows = 0;
        foreach (var bar in barList)
        {
            if (bar.Close <= 0 || !double.IsFinite(bar.Close))
            {
                throw new ArgumentException("Invalid price");
            }

            symbolParameter.Value = bar.Symbol;
            timestampParameter.Value = bar.Timestamp.ToString("O", CultureInfo.InvariantCulture);
            closeParameter.Value = bar.Close;
            providerParameter.Value = NormalizeProvider(bar.Provider);
            affectedRows += await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        return affectedRows;
    }

    public async Task<int> DeleteAllBarsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var transaction = await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = SqliteHistoricalStatements.DeleteAllBarsSql;

        var deletedRows = await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deletedRows;
    }

    private static string NormalizeProvider(string? provider)
    {
        return string.IsNullOrWhiteSpace(provider) ? "Unknown" : provider.Trim();
    }

    public async Task UpsertContextAsync(HistoricalContext c, CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        var cmd = db.CreateCommand();
        cmd.CommandText = SqliteHistoricalStatements.UpsertContextSql;
        cmd.Parameters.AddWithValue("$id", c.EventId);
        cmd.Parameters.AddWithValue("$i", (object?)c.Inflation ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$p", (object?)c.PolicyRate ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$v", (object?)c.Volatility ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$e", (object?)c.ExpectedProbability ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$r", (object?)c.Regime ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<HistoricalEvent>> EventsAsync(DateTimeOffset asOf, CancellationToken cancellationToken = default)
    {
        var list = new List<HistoricalEvent>();
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        var cmd = db.CreateCommand();
        cmd.CommandText = SqliteHistoricalStatements.GetEventsBeforeSql;
        cmd.Parameters.AddWithValue("$asof", asOf.ToString("O"));
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            list.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), DateTimeOffset.Parse(r.GetString(3), CultureInfo.InvariantCulture), DateTimeOffset.Parse(r.GetString(4), CultureInfo.InvariantCulture), r.GetDouble(5), r.IsDBNull(6) ? null : r.GetDouble(6), r.GetString(7), r.GetString(8)));
        }

        return list;
    }

    public async Task<IReadOnlyList<HistoricalBar>> BarsAsync(string symbol, DateTimeOffset asOf, CancellationToken cancellationToken = default)
    {
        var list = new List<HistoricalBar>();
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        var cmd = db.CreateCommand();
        cmd.CommandText = SqliteHistoricalStatements.GetBarsBeforeSql;
        cmd.Parameters.AddWithValue("$s", symbol);
        cmd.Parameters.AddWithValue("$asof", asOf.ToString("O"));
        await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await r.ReadAsync(cancellationToken))
        {
            list.Add(new(r.GetString(0), DateTimeOffset.Parse(r.GetString(1), CultureInfo.InvariantCulture), r.GetDouble(2), r.GetString(3)));
        }

        return list;
    }

    public async Task<IReadOnlyList<(HistoricalEvent Event, HistoricalContext Context)>> AnalogsAsync(DateTimeOffset asOf, string category, CancellationToken cancellationToken = default)
    {
        var events = (await EventsAsync(asOf, cancellationToken)).Where(e => e.Category.Equals(category, StringComparison.OrdinalIgnoreCase)).ToArray();
        var result = new List<(HistoricalEvent, HistoricalContext)>();
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        foreach (var ev in events)
        {
            var cmd = db.CreateCommand();
            cmd.CommandText = SqliteHistoricalStatements.GetContextByEventIdSql;
            cmd.Parameters.AddWithValue("$id", ev.Id);
            await using var r = await cmd.ExecuteReaderAsync(cancellationToken);
            if (await r.ReadAsync(cancellationToken))
            {
                result.Add((ev, new HistoricalContext(ev.Id, r.IsDBNull(0) ? null : r.GetDouble(0), r.IsDBNull(1) ? null : r.GetDouble(1), r.IsDBNull(2) ? null : r.GetDouble(2), r.IsDBNull(3) ? null : r.GetDouble(3), r.IsDBNull(4) ? null : r.GetString(4))));
            }
        }

        return result;
    }
}
