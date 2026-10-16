using System.Text.Json;
using AlgoTrader.DocumentProcessing;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

internal sealed class MarketRevisionJournal(string connectionString)
{
    private readonly SemaphoreSlim _initializationGate = new(1, 1);
    private bool _initialized;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await _initializationGate.WaitAsync(cancellationToken);
        try
        {
            if (!_initialized)
            {
                await new SqliteMarketBarRejectionStore(connectionString).InitializeAsync(cancellationToken);
                await new SqliteInstrumentCatalogStore(connectionString).InitializeAsync(cancellationToken);
                await SqliteDataModelMigration.ApplyAsync(connectionString, "market-revisions", 1,
                    MarketRevisionSql.SchemaSql, cancellationToken);
                _initialized = true;
            }
        }
        finally
        {
            _initializationGate.Release();
        }
    }

    public static string Fingerprint(MarketBarInput bar)
    {
        var normalized = Normalize(bar) with
        {
            Provider = bar.Provider.Trim().ToUpperInvariant()
        };
        // Optional adjusted fields omit nulls: legacy payloads retain their exact checksum.
        return ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(normalized));
    }

    private static MarketBarInput Normalize(MarketBarInput bar) => bar with
    {
        Symbol = bar.Symbol.ToUpperInvariant(),
        Provider = bar.Provider.Trim(),
        TimestampUtc = bar.TimestampUtc.ToUniversalTime(),
        Volume = bar.Volume == 0 ? 0 : bar.Volume
    };

    public static SqliteCommand CreateAppendCommand(SqliteConnection db, SqliteTransaction transaction)
    {
        var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = MarketRevisionSql.AppendSql;
        foreach (var name in new[] { "$id", "$symbol", "$provider", "$instrument", "$catalog", "$size", "$adjustment", "$hash", "$json" })
        {
            command.Parameters.Add(name, SqliteType.Text);
        }

        command.Parameters.Add("$bar", SqliteType.Integer);
        command.Parameters.Add("$captured", SqliteType.Integer);
        return command;
    }

    public static async Task AppendAsync(SqliteCommand command, MarketBarInput bar, long capturedTicks, CancellationToken cancellationToken)
    {
        var normalized = Normalize(bar);
        command.Parameters["$id"].Value = Guid.NewGuid().ToString("N");
        command.Parameters["$symbol"].Value = normalized.Symbol;
        command.Parameters["$bar"].Value = normalized.TimestampUtc.UtcDateTime.Ticks;
        command.Parameters["$provider"].Value = normalized.Provider;
        command.Parameters["$instrument"].Value = (object?)normalized.SourceInstrumentId ?? DBNull.Value;
        command.Parameters["$catalog"].Value = (object?)normalized.CatalogVersionId ?? DBNull.Value;
        command.Parameters["$size"].Value = normalized.BarSize;
        command.Parameters["$adjustment"].Value = normalized.Adjustment;
        command.Parameters["$hash"].Value = Fingerprint(normalized);
        command.Parameters["$json"].Value = JsonSerializer.Serialize(normalized);
        command.Parameters["$captured"].Value = capturedTicks;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<MarketBarRevision[]> ReadAsync(string symbol, DateTimeOffset knownBy,
        DateTimeOffset? earliestBar, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(symbol) || earliestBar > knownBy)
        {
            throw new ArgumentException("Invalid price revision window.");
        }

        await InitializeAsync(cancellationToken);
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = MarketRevisionSql.ReadSql;
        command.Parameters.AddWithValue("$symbol", symbol.ToUpperInvariant());
        command.Parameters.AddWithValue("$known", knownBy.UtcDateTime.Ticks);
        command.Parameters.AddWithValue("$from", earliestBar?.UtcDateTime.Ticks ?? 0);
        var revisions = new List<MarketBarRevision>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var bar = JsonSerializer.Deserialize<MarketBarInput>(reader.GetString(1))
                ?? throw new InvalidDataException("Empty price revision.");
            if (Fingerprint(bar) != reader.GetString(2))
            {
                throw new InvalidDataException("Price revision checksum mismatch.");
            }

            revisions.Add(new(reader.GetString(0), bar, new DateTimeOffset(reader.GetInt64(3), TimeSpan.Zero)));
        }

        if (revisions.Count > 100000)
        {
            throw new InvalidOperationException("Price revision limit exceeded; request a narrower bar window.");
        }

        return revisions.ToArray();
    }
}
