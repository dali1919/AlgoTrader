using AlgoTrader.Application.Ports;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteDiscoveryRunStore(string connection) : IDiscoveryRunStore
{
    public async Task SaveAsync(string id, DateTimeOffset cutoff, string reportJson, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS discovery_runs (id TEXT PRIMARY KEY,cutoff TEXT NOT NULL,created_at TEXT NOT NULL,report_json TEXT NOT NULL)";
        await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = "INSERT INTO discovery_runs(id,cutoff,created_at,report_json) VALUES($id,$cutoff,$created,$json)";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$cutoff", cutoff.ToString("O"));
        command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
        command.Parameters.AddWithValue("$json", reportJson);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<string?> ReadAsync(string id, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connection);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT report_json FROM discovery_runs WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        return (string?)await command.ExecuteScalarAsync(cancellationToken);
    }
}
