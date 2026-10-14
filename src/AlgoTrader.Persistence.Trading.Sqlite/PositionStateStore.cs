using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Trading;

public sealed class PositionStateStore(string connectionString) : IPositionStateStore
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS position_states (portfolio TEXT NOT NULL, symbol TEXT NOT NULL, phase INTEGER NOT NULL, exposure REAL NOT NULL, updated_at TEXT NOT NULL, PRIMARY KEY(portfolio,symbol))";
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<PositionState?> LoadAsync(string portfolio, string symbol, CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT phase,exposure,updated_at FROM position_states WHERE portfolio=$p AND symbol=$s";
        cmd.Parameters.AddWithValue("$p", portfolio);
        cmd.Parameters.AddWithValue("$s", symbol);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new(symbol, (PositionPhase)reader.GetInt32(0), reader.GetDouble(1), DateTimeOffset.Parse(reader.GetString(2)));
    }

    public async Task SaveAsync(string portfolio, PositionState state, CancellationToken cancellationToken = default)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO position_states(portfolio,symbol,phase,exposure,updated_at) VALUES($p,$s,$phase,$e,$t) ON CONFLICT(portfolio,symbol) DO UPDATE SET phase=excluded.phase,exposure=excluded.exposure,updated_at=excluded.updated_at WHERE excluded.updated_at > position_states.updated_at";
        cmd.Parameters.AddWithValue("$p", portfolio);
        cmd.Parameters.AddWithValue("$s", state.Symbol);
        cmd.Parameters.AddWithValue("$phase", (int)state.Phase);
        cmd.Parameters.AddWithValue("$e", state.TargetExposure);
        cmd.Parameters.AddWithValue("$t", state.UpdatedAt.ToString("O"));
        if (await cmd.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            throw new InvalidOperationException("Stale position update");
        }
    }
}
