using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Trading;

public sealed class StrategyConfigurationStore(string connectionString) : IStrategyConfigurationStore
{
    private SqliteConnection Open() => new(connectionString);
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS strategy_configurations (id TEXT PRIMARY KEY, settings_json TEXT NOT NULL, updated_at TEXT NOT NULL)";
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SaveAsync(string id, StrategyEngineSettings settings, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 80 || !System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-zA-Z0-9_-]+$"))
        {
            throw new ArgumentException("Invalid config id");
        }

        if (settings.Allocations is null || settings.Allocations.Any(a => a.CapitalWeight < 0 || !double.IsFinite(a.CapitalWeight)) || settings.Allocations.Where(a => a.Enabled).Sum(a => a.CapitalWeight) > 1.000000001)
        {
            throw new ArgumentException("Invalid allocation");
        }

        await using var db = Open();
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO strategy_configurations(id,settings_json,updated_at) VALUES($id,$json,$time) ON CONFLICT(id) DO UPDATE SET settings_json=excluded.settings_json,updated_at=excluded.updated_at";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(settings));
        cmd.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<SavedStrategyConfiguration?> LoadAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var db = Open();
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT settings_json,updated_at FROM strategy_configurations WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new(id, JsonSerializer.Deserialize<StrategyEngineSettings>(reader.GetString(0))!, DateTimeOffset.Parse(reader.GetString(1)));
    }

    public async Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken = default)
    {
        var result = new List<string>();
        await using var db = Open();
        await db.OpenAsync(cancellationToken);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT id FROM strategy_configurations ORDER BY id";
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }
}
