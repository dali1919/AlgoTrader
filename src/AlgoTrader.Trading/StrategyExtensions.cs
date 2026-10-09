using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Trading;

// Only load locally approved, trusted assemblies. AssemblyLoadContext is NOT a security sandbox.
public static class TrustedStrategyPluginLoader
{
    public static IReadOnlyList<string> Load(StrategyRegistry registry, string directory, IReadOnlyDictionary<string,string> approvedSha256)
    {
        var loaded = new List<string>();
        if (!Directory.Exists(directory)) return loaded;
        foreach (var path in Directory.GetFiles(directory, "*.dll").OrderBy(x => x, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (!approvedSha256.TryGetValue(name, out var expected)) continue;
            var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"Unapproved plugin hash: {name}");
            var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(path));
            foreach (var type in assembly.GetExportedTypes().Where(t => typeof(IPortfolioStrategy).IsAssignableFrom(t) && t.IsClass && !t.IsAbstract && t.GetConstructor(Type.EmptyTypes) is not null))
            {
                Func<IPortfolioStrategy> factory = () => (IPortfolioStrategy)Activator.CreateInstance(type)!;
                registry.Register(factory().Metadata.Id, factory);
                loaded.Add(factory().Metadata.Id);
            }
        }
        return loaded;
    }
}

public sealed record SavedStrategyConfiguration(string Id, StrategyEngineSettings Settings, DateTimeOffset UpdatedAt);
public sealed class StrategyConfigurationStore(string connectionString)
{
    private SqliteConnection Open() => new(connectionString);
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var db = Open(); await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE IF NOT EXISTS strategy_configurations (id TEXT PRIMARY KEY, settings_json TEXT NOT NULL, updated_at TEXT NOT NULL)";
        await cmd.ExecuteNonQueryAsync(ct);
    }
    public async Task SaveAsync(string id, StrategyEngineSettings settings, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 80 || !System.Text.RegularExpressions.Regex.IsMatch(id, "^[a-zA-Z0-9_-]+$")) throw new ArgumentException("Invalid config id");
        if (settings.Allocations is null || settings.Allocations.Any(a => a.CapitalWeight < 0 || !double.IsFinite(a.CapitalWeight)) || settings.Allocations.Where(a => a.Enabled).Sum(a => a.CapitalWeight) > 1.000000001) throw new ArgumentException("Invalid allocation");
        await using var db = Open(); await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO strategy_configurations(id,settings_json,updated_at) VALUES($id,$json,$time) ON CONFLICT(id) DO UPDATE SET settings_json=excluded.settings_json,updated_at=excluded.updated_at";
        cmd.Parameters.AddWithValue("$id", id); cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(settings)); cmd.Parameters.AddWithValue("$time", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }
    public async Task<SavedStrategyConfiguration?> LoadAsync(string id, CancellationToken ct = default)
    {
        await using var db = Open(); await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT settings_json,updated_at FROM strategy_configurations WHERE id=$id"; cmd.Parameters.AddWithValue("$id", id);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new(id, JsonSerializer.Deserialize<StrategyEngineSettings>(reader.GetString(0))!, DateTimeOffset.Parse(reader.GetString(1)));
    }
    public async Task<IReadOnlyList<string>> ListAsync(CancellationToken ct = default)
    {
        var result = new List<string>(); await using var db = Open(); await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT id FROM strategy_configurations ORDER BY id";
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct)) result.Add(reader.GetString(0));
        return result;
    }
}

public enum PositionPhase { Invested, Defensive, Reentry }
public sealed record PositionState(string Symbol, PositionPhase Phase, double TargetExposure, DateTimeOffset UpdatedAt);
public sealed class EventDrivenStateMachine(double exitThreshold = 0.7, double reentryThreshold = 0.3, double reentryStep = 0.25)
{
    public PositionState Advance(string symbol, PositionState? previous, double risk, DateTimeOffset now)
    {
        if (!double.IsFinite(risk) || risk < 0 || risk > 1) throw new ArgumentOutOfRangeException(nameof(risk));
        if (exitThreshold <= reentryThreshold || exitThreshold > 1 || reentryThreshold < 0 || reentryStep <= 0 || reentryStep > 1) throw new ArgumentException("Invalid thresholds");
        if (previous is not null && now <= previous.UpdatedAt) throw new ArgumentException("State updates must be strictly chronological");
        var state = previous ?? new(symbol, PositionPhase.Invested, 1, DateTimeOffset.MinValue);
        if (risk >= exitThreshold) return new(symbol, PositionPhase.Defensive, 0, now);
        if (state.Phase == PositionPhase.Defensive && risk > reentryThreshold) return state with { UpdatedAt = now };
        if (state.Phase == PositionPhase.Defensive) return new(symbol, PositionPhase.Reentry, reentryStep, now);
        if (state.Phase == PositionPhase.Reentry)
        {
            if (risk > reentryThreshold) return state with { UpdatedAt = now };
            var exposure = Math.Min(1, state.TargetExposure + reentryStep);
            return new(symbol, exposure >= 1 ? PositionPhase.Invested : PositionPhase.Reentry, exposure, now);
        }
        return state with { UpdatedAt = now };
    }
}

public sealed class PositionStateStore(string connectionString)
{
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(connectionString); await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand(); cmd.CommandText = "CREATE TABLE IF NOT EXISTS position_states (portfolio TEXT NOT NULL, symbol TEXT NOT NULL, phase INTEGER NOT NULL, exposure REAL NOT NULL, updated_at TEXT NOT NULL, PRIMARY KEY(portfolio,symbol))";
        await cmd.ExecuteNonQueryAsync(ct);
    }
    public async Task<PositionState?> LoadAsync(string portfolio, string symbol, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(connectionString); await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand(); cmd.CommandText = "SELECT phase,exposure,updated_at FROM position_states WHERE portfolio=$p AND symbol=$s";
        cmd.Parameters.AddWithValue("$p", portfolio); cmd.Parameters.AddWithValue("$s", symbol);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new(symbol, (PositionPhase)reader.GetInt32(0), reader.GetDouble(1), DateTimeOffset.Parse(reader.GetString(2)));
    }
    public async Task SaveAsync(string portfolio, PositionState state, CancellationToken ct = default)
    {
        await using var db = new SqliteConnection(connectionString); await db.OpenAsync(ct);
        await using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO position_states(portfolio,symbol,phase,exposure,updated_at) VALUES($p,$s,$phase,$e,$t) ON CONFLICT(portfolio,symbol) DO UPDATE SET phase=excluded.phase,exposure=excluded.exposure,updated_at=excluded.updated_at WHERE excluded.updated_at > position_states.updated_at";
        cmd.Parameters.AddWithValue("$p", portfolio); cmd.Parameters.AddWithValue("$s", state.Symbol); cmd.Parameters.AddWithValue("$phase", (int)state.Phase); cmd.Parameters.AddWithValue("$e", state.TargetExposure); cmd.Parameters.AddWithValue("$t", state.UpdatedAt.ToString("O"));
        if (await cmd.ExecuteNonQueryAsync(ct) == 0) throw new InvalidOperationException("Stale position update");
    }
}
