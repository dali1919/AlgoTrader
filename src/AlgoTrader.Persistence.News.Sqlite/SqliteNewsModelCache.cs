using AlgoTrader.DocumentProcessing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteNewsModelCache(string connectionString) : AlgoTrader.Persistence.News.INewsModelCache
{
    private const string Schema = """
        CREATE TABLE news_model_claims(cache_key TEXT PRIMARY KEY CHECK(LENGTH(cache_key)=64),created_ticks INTEGER NOT NULL);
        CREATE TABLE news_model_outputs(cache_key TEXT PRIMARY KEY REFERENCES news_model_claims(cache_key),
            state TEXT NOT NULL CHECK(state IN ('complete','failed')),payload TEXT NOT NULL,
            content_hash TEXT NOT NULL CHECK(LENGTH(content_hash)=64),recorded_ticks INTEGER NOT NULL);
        CREATE TRIGGER news_claim_no_update BEFORE UPDATE ON news_model_claims BEGIN SELECT RAISE(ABORT,'Immutable model claim'); END;
        CREATE TRIGGER news_claim_no_delete BEFORE DELETE ON news_model_claims BEGIN SELECT RAISE(ABORT,'Immutable model claim'); END;
        CREATE TRIGGER news_output_no_update BEFORE UPDATE ON news_model_outputs BEGIN SELECT RAISE(ABORT,'Immutable model output'); END;
        CREATE TRIGGER news_output_no_delete BEFORE DELETE ON news_model_outputs BEGIN SELECT RAISE(ABORT,'Immutable model output'); END;
        """;

    public Task InitializeAsync(CancellationToken cancellationToken) =>
        SqliteDataModelMigration.ApplyAsync(connectionString, "news-agent", 1, Schema, cancellationToken);

    public async Task<bool> TryClaimAsync(string key, CancellationToken cancellationToken)
    {
        ValidateKey(key);
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO news_model_claims VALUES($key,$now) ON CONFLICT(cache_key) DO NOTHING";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.UtcTicks);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<string?> ReadAsync(string key, CancellationToken cancellationToken)
    {
        ValidateKey(key);
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT state,payload,content_hash FROM news_model_outputs WHERE cache_key=$key";
        command.Parameters.AddWithValue("$key", key);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }
        var payload = reader.GetString(1);
        if (ContentFingerprint.ComputeSha256Hex(payload) != reader.GetString(2))
        {
            throw new InvalidDataException("News cache checksum mismatch.");
        }
        return reader.GetString(0) == "complete" ? payload : null;
    }

    public Task CompleteAsync(string key, string json, CancellationToken cancellationToken) =>
        SaveAsync(key, "complete", json, cancellationToken);

    public Task FailAsync(string key, string reason, CancellationToken cancellationToken) =>
        SaveAsync(key, "failed", reason, cancellationToken);

    private async Task SaveAsync(string key, string state, string payload, CancellationToken cancellationToken)
    {
        ValidateKey(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);
        if (payload.Length > 1_000_000)
        {
            throw new ArgumentException("Model cache output exceeds the configured storage ceiling.");
        }
        await using var db = await OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "INSERT INTO news_model_outputs VALUES($key,$state,$payload,$hash,$now) ON CONFLICT(cache_key) DO NOTHING";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$state", state);
        command.Parameters.AddWithValue("$payload", payload);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(payload));
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.UtcTicks);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = "SELECT state || ':' || payload FROM news_model_outputs WHERE cache_key=$key";
            if (await command.ExecuteScalarAsync(cancellationToken) as string != state + ":" + payload)
            {
                throw new InvalidOperationException("A claimed model call has an immutable outcome.");
            }
        }
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true }.ToString());
        await db.OpenAsync(cancellationToken);
        return db;
    }

    private static void ValidateKey(string key)
    {
        if (key.Length != 64 || !key.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Invalid model cache key.");
        }
    }
}
