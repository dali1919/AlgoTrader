using System.Globalization;
using System.Text.Json;
using AlgoTrader.Application.Ports;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteTradingCalendarStore(string connectionString) : ITradingCalendarStore
{
    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        return SqliteDataModelMigration.ApplyAsync(connectionString, "trading-calendar", 1,
            TradingCalendarSql.SchemaSql, cancellationToken);
    }

    public async Task SaveAsync(TradingCalendarSnapshot snapshot, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TradingCalendarIntegrity.Validate(snapshot);
        var canonical = snapshot with
        {
            ReferenceSources = ReferenceSourceIntegrity.Canonicalize(snapshot.ReferenceSources),
            Days = snapshot.Days.OrderBy(day => day.Date).Select(day => day with
            {
                OpenUtc = day.OpenUtc?.ToUniversalTime(),
                CloseUtc = day.CloseUtc?.ToUniversalTime(),
                ClosureReason = string.IsNullOrEmpty(day.ClosureReason) ? null : day.ClosureReason
            }).ToArray()
        };
        var json = JsonSerializer.Serialize(canonical);
        var hash = ContentFingerprint.ComputeSha256Hex(json);
        var options = new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true };
        await using var db = new SqliteConnection(options.ToString());
        await db.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await db.BeginTransactionAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = TradingCalendarSql.InsertVersionSql;
        command.Parameters.AddWithValue("$id", canonical.Id);
        command.Parameters.AddWithValue("$calendar", canonical.CalendarId);
        command.Parameters.AddWithValue("$from", canonical.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$to", canonical.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$json", json);
        command.Parameters.AddWithValue("$hash", hash);
        command.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            command.CommandText = TradingCalendarSql.ReadByIdSql;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken) || reader.GetString(1) != hash)
            {
                throw new InvalidOperationException("Calendar version IDs are immutable; create a new version.");
            }
        }
        else
        {
            command.CommandText = TradingCalendarSql.InsertDaysSql;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<TradingCalendarSnapshot?> GetCoveringAsync(string calendarId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var snapshots = await ReadAsync(calendarId, from, to, TradingCalendarSql.ReadCoveringSql, cancellationToken);
        return snapshots.FirstOrDefault();
    }

    public Task<IReadOnlyList<TradingCalendarSnapshot>> GetIntersectingAsync(string calendarId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        return ReadAsync(calendarId, from, to, TradingCalendarSql.ReadIntersectingSql, cancellationToken);
    }

    private async Task<IReadOnlyList<TradingCalendarSnapshot>> ReadAsync(string calendarId, DateOnly from, DateOnly to,
        string sql, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            throw new ArgumentException("Invalid calendar window.");
        }

        await using var db = new SqliteConnection(connectionString);
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$calendar", calendarId);
        command.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$to", to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var snapshots = new List<TradingCalendarSnapshot>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var json = reader.GetString(0);
            if (ContentFingerprint.ComputeSha256Hex(json) != reader.GetString(1))
            {
                throw new InvalidDataException("Calendar checksum mismatch.");
            }

            var snapshot = JsonSerializer.Deserialize<TradingCalendarSnapshot>(json)
                ?? throw new InvalidDataException("Calendar snapshot is empty.");
            TradingCalendarIntegrity.Validate(snapshot);
            snapshots.Add(snapshot);
        }
        return snapshots;
    }
}
