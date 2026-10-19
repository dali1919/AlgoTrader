using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteMacroSourceStore(string connectionString, TimeProvider? clock = null) : AlgoTrader.Persistence.Macro.IMacroSourceStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        SqliteDataModelMigration.ApplyAsync(connectionString, "macro-sources", 1, MacroSourceSql.Schema, cancellationToken);

    public async Task SaveAsync(string series, DateOnly date, double value, DateTimeOffset availableAt, string source, CancellationToken cancellationToken)
    {
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await AppendAsync(db, transaction, series, date, value, availableAt, source, (clock ?? TimeProvider.System).GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public static async Task AppendAsync(SqliteConnection db, SqliteTransaction transaction, string series, DateOnly date, double value,
        DateTimeOffset availableAt, string source, DateTimeOffset recordedAt, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(series) || series.Length > 100 || string.IsNullOrWhiteSpace(source) || source.Length > 200
            || !double.IsFinite(value) || date > DateOnly.FromDateTime(availableAt.UtcDateTime))
        {
            throw new ArgumentException("Invalid observed macro vintage.");
        }
        var row = new NativeMacroVintage("", series, date, value, availableAt.ToUniversalTime(), source, DateTimeOffset.UnixEpoch);
        var identity = ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(row));
        row = row with
        {
            VersionId = identity,
            RecordedAtUtc = recordedAt.ToUniversalTime()
        };
        var json = JsonSerializer.Serialize(row);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO macro_source_versions VALUES($id,$series,$date,$available,$recorded,$json,$hash) ON CONFLICT(id) DO NOTHING";
        command.Parameters.AddWithValue("$id", identity);
        command.Parameters.AddWithValue("$series", series);
        command.Parameters.AddWithValue("$date", date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$available", row.AvailableAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$recorded", row.RecordedAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", ContentFingerprint.ComputeSha256Hex(json));
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = "SELECT payload_json,content_hash FROM macro_source_versions WHERE id=$id";
            await using var existing = await command.ExecuteReaderAsync(cancellationToken);
            if (!await existing.ReadAsync(cancellationToken))
            {
                throw new InvalidDataException("Macro replay has no retained version.");
            }
            Decode(existing.GetString(0), existing.GetString(1));
        }
    }

    internal static NativeMacroVintage Decode(string json, string hash)
    {
        if (ContentFingerprint.ComputeSha256Hex(json) != hash)
        {
            throw new InvalidDataException("Macro source checksum mismatch.");
        }
        var row = JsonSerializer.Deserialize<NativeMacroVintage>(json) ?? throw new InvalidDataException("Macro source is absent.");
        if (ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(row with
        {
            VersionId = "",
            RecordedAtUtc = DateTimeOffset.UnixEpoch
        })) != row.VersionId)
        {
            throw new InvalidDataException("Macro source identity mismatch.");
        }
        return row;
    }

    public async Task<NativeMacroVintage[]> ReadVintagesAsync(string series, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(series) || temporalMode is not ("StrictObservedAsOf" or "HistoricalReconstruction"))
        {
            throw new ArgumentException("Invalid macro scope or temporal mode.");
        }
        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT payload_json,content_hash FROM macro_source_versions WHERE series=$series AND available_ticks<=$at AND ($strict=0 OR observed_ticks<=$at) ORDER BY observation_date,available_ticks,id LIMIT 100001";
        command.Parameters.AddWithValue("$series", series);
        command.Parameters.AddWithValue("$at", asOfUtc.UtcTicks);
        command.Parameters.AddWithValue("$strict", temporalMode == "StrictObservedAsOf" ? 1 : 0);
        var rows = new List<NativeMacroVintage>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(Decode(reader.GetString(0), reader.GetString(1)));
        }
        if (rows.Count > 100000)
        {
            throw new ContentReadLimitExceededException("Macro source window exceeds the bounded profile; request a narrower date range or series scope.");
        }
        return rows.ToArray();
    }
}

