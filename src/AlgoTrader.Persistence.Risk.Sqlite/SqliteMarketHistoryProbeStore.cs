using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteMarketHistoryProbeStore(string connectionString) : IMarketHistoryProbeStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) =>
        SqliteDataModelMigration.ApplyAsync(connectionString, "market-history-probes", 1, MarketHistoryProbeSql.Schema, cancellationToken);

    public async Task<MarketHistoryProbe[]> ReadAsync(string sourceKey, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = MarketHistoryProbeSql.Read;
        command.Parameters.AddWithValue("$key", sourceKey);
        var rows = new List<MarketHistoryProbe>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new(sourceKey, DateOnly.FromDayNumber(reader.GetInt32(0)), DateOnly.FromDayNumber(reader.GetInt32(1)),
                new(reader.GetInt64(2), TimeSpan.Zero), new(reader.GetInt64(3), TimeSpan.Zero)));
        }
        return rows.ToArray();
    }

    public async Task SaveAsync(MarketHistoryProbe probe, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(probe.SourceKey) || probe.To < probe.From || probe.RetryAfterUtc <= probe.ObservedAtUtc)
        {
            throw new ArgumentException("Invalid historical source probe.");
        }
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = MarketHistoryProbeSql.Save;
        command.Parameters.AddWithValue("$key", probe.SourceKey);
        command.Parameters.AddWithValue("$from", probe.From.DayNumber);
        command.Parameters.AddWithValue("$to", probe.To.DayNumber);
        command.Parameters.AddWithValue("$observed", probe.ObservedAtUtc.UtcTicks);
        command.Parameters.AddWithValue("$retry", probe.RetryAfterUtc.UtcTicks);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = MarketHistoryProbeSql.Clear;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
