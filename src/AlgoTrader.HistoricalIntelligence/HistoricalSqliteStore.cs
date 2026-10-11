using System.Globalization;
using System.Text.Json;
using AlgoTrader.Quant;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HistoricalIntelligence;

public sealed class HistoricalSqliteStore(string connectionString)
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        var cmd = db.CreateCommand();
        cmd.CommandText = """
CREATE TABLE IF NOT EXISTS historical_events(id TEXT PRIMARY KEY,category TEXT NOT NULL,region TEXT NOT NULL,occurred_at TEXT NOT NULL,first_known_at TEXT NOT NULL,severity REAL NOT NULL,surprise REAL,source_url TEXT NOT NULL,description TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS historical_bars(symbol TEXT NOT NULL,ts TEXT NOT NULL,close REAL NOT NULL CHECK(close>0),provider TEXT NOT NULL DEFAULT 'Unknown',PRIMARY KEY(symbol,ts));
CREATE TABLE IF NOT EXISTS historical_contexts(event_id TEXT PRIMARY KEY,inflation REAL,policy_rate REAL,volatility REAL,expected_probability REAL,regime TEXT,FOREIGN KEY(event_id) REFERENCES historical_events(id));
CREATE INDEX IF NOT EXISTS idx_events_known ON historical_events(first_known_at);
""";
        await cmd.ExecuteNonQueryAsync(cancellationToken);
        await EnsureHistoricalBarProviderColumnAsync(db, cancellationToken);
    }

    private static async Task EnsureHistoricalBarProviderColumnAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA table_info(historical_bars);";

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
            alter.CommandText = """
                ALTER TABLE historical_bars
                ADD COLUMN provider TEXT NOT NULL DEFAULT 'Unknown';
                """;
            await alter.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public async Task UpsertEventAsync(HistoricalEvent e, CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO historical_events VALUES($id,$cat,$region,$occurred,$known,$severity,$surprise,$url,$desc) ON CONFLICT(id) DO UPDATE SET category=excluded.category,region=excluded.region,occurred_at=excluded.occurred_at,first_known_at=excluded.first_known_at,severity=excluded.severity,surprise=excluded.surprise,source_url=excluded.source_url,description=excluded.description";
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

    public async Task UpsertBarsAsync(IEnumerable<HistoricalBar> bars, CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var tx = await db.BeginTransactionAsync(cancellationToken);
        foreach (var bar in bars)
        {
            if (bar.Close <= 0 || !double.IsFinite(bar.Close))
            {
                throw new ArgumentException("Invalid price");
            }

            var cmd = db.CreateCommand();
            cmd.Transaction = (SqliteTransaction)tx;
            cmd.CommandText = "INSERT INTO historical_bars(symbol,ts,close,provider) VALUES($s,$t,$c,$provider) ON CONFLICT(symbol,ts) DO UPDATE SET close=excluded.close,provider=excluded.provider";
            cmd.Parameters.AddWithValue("$s", bar.Symbol);
            cmd.Parameters.AddWithValue("$t", bar.Timestamp.ToString("O"));
            cmd.Parameters.AddWithValue("$c", bar.Close);
            cmd.Parameters.AddWithValue("$provider", NormalizeProvider(bar.Provider));
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
    }

    public async Task<int> DeleteAllBarsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var transaction = await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = "DELETE FROM historical_bars;";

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
        cmd.CommandText = "INSERT INTO historical_contexts VALUES($id,$i,$p,$v,$e,$r) ON CONFLICT(event_id) DO UPDATE SET inflation=excluded.inflation,policy_rate=excluded.policy_rate,volatility=excluded.volatility,expected_probability=excluded.expected_probability,regime=excluded.regime";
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
        cmd.CommandText = "SELECT id,category,region,occurred_at,first_known_at,severity,surprise,source_url,description FROM historical_events WHERE first_known_at<$asof ORDER BY first_known_at";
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
        cmd.CommandText = "SELECT symbol,ts,close,provider FROM historical_bars WHERE symbol=$s AND ts<$asof ORDER BY ts";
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
            cmd.CommandText = "SELECT inflation,policy_rate,volatility,expected_probability,regime FROM historical_contexts WHERE event_id=$id";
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
