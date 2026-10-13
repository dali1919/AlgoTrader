using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.Infrastructure;

public sealed class AdoMarketBarRepository(
    string connectionString,
    ILogger<AdoMarketBarRepository> log)
{
    // Single writer transaction and prepared parameterized command. SQLite WAL permits concurrent readers.
    public Task<MarketBarRevision[]> ReadRevisionsAsync(string symbol, DateTimeOffset knownBy, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    public Task<int> UpsertAsync(
        IReadOnlyList<MarketBarInput> bars,
        CancellationToken cancellationToken)
    {
        return WriteBarsAsync(bars, insertOnly: false, cancellationToken);
    }

    public Task<int> InsertMissingAsync(
        IReadOnlyList<MarketBarInput> bars,
        CancellationToken cancellationToken)
    {
        return WriteBarsAsync(bars, insertOnly: true, cancellationToken);
    }

    private async Task<int> WriteBarsAsync(
        IReadOnlyList<MarketBarInput> bars,
        bool insertOnly,
        CancellationToken cancellationToken)
    {
        if (bars.Count > 100_000)
        {
            throw new ArgumentOutOfRangeException(nameof(bars));
        }

        foreach (var bar in bars)
        {
            if (IsInvalidBar(bar))
            {
                throw new ArgumentException("Invalid OHLCV bar");
            }
        }

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = insertOnly
            ? """
                INSERT INTO MarketBars (
                    Symbol, TimestampUtc, Open, High, Low, Close, Volume, Provider)
                VALUES (
                    $symbol, $timestamp, $open, $high, $low, $close, $volume, $provider)
                ON CONFLICT(Symbol, TimestampUtc) DO NOTHING;
                """
            : """
                INSERT INTO MarketBars (
                    Symbol, TimestampUtc, Open, High, Low, Close, Volume, Provider)
                VALUES (
                    $symbol, $timestamp, $open, $high, $low, $close, $volume, $provider)
                ON CONFLICT(Symbol, TimestampUtc) DO UPDATE SET
                    Open = excluded.Open,
                    High = excluded.High,
                    Low = excluded.Low,
                    Close = excluded.Close,
                    Volume = excluded.Volume,
                    Provider = excluded.Provider;
                """;

        var symbolParameter = command.Parameters.Add("$symbol", SqliteType.Text);
        var timestampParameter = command.Parameters.Add("$timestamp", SqliteType.Text);
        var openParameter = command.Parameters.Add("$open", SqliteType.Real);
        var highParameter = command.Parameters.Add("$high", SqliteType.Real);
        var lowParameter = command.Parameters.Add("$low", SqliteType.Real);
        var closeParameter = command.Parameters.Add("$close", SqliteType.Real);
        var volumeParameter = command.Parameters.Add("$volume", SqliteType.Real);
        var providerParameter = command.Parameters.Add("$provider", SqliteType.Text);

        command.Prepare();
        var affectedRows = 0;

        foreach (var bar in bars)
        {
            symbolParameter.Value = bar.Symbol.ToUpperInvariant();
            timestampParameter.Value = bar.TimestampUtc
                .ToUniversalTime()
                .ToString("O", CultureInfo.InvariantCulture);
            openParameter.Value = bar.Open;
            highParameter.Value = bar.High;
            lowParameter.Value = bar.Low;
            closeParameter.Value = bar.Close;
            volumeParameter.Value = bar.Volume;
            providerParameter.Value = NormalizeProvider(bar.Provider);

            affectedRows += await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        log.LogInformation(
            "Processed {BarCount} OHLCV rows; {AffectedRows} rows affected",
            bars.Count,
            affectedRows);
        return affectedRows;
    }

    public async Task<int> DeleteAllAsync(CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = "DELETE FROM MarketBars;";

        var deletedRows = await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deletedRows;
    }

    public async Task<IReadOnlyList<MarketBarInput>> ReadAsync(
        string symbol,
        DateTimeOffset from,
        DateTimeOffset to,
        int limit,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(symbol) || to < from)
        {
            throw new ArgumentException("Invalid query");
        }

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Symbol, TimestampUtc, Open, High, Low, Close, Volume, Provider
            FROM MarketBars
            WHERE Symbol = $symbol
                AND TimestampUtc >= $from
                AND TimestampUtc <= $to
            ORDER BY TimestampUtc
            LIMIT $limit;
            """;
        command.Parameters.AddWithValue("$symbol", symbol.ToUpperInvariant());
        command.Parameters.AddWithValue("$from", from.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$to", to.ToUniversalTime().ToString("O"));
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 100_000));

        var results = new List<MarketBarInput>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new MarketBarInput(
                reader.GetString(0),
                DateTimeOffset.Parse(reader.GetString(1), CultureInfo.InvariantCulture),
                reader.GetDouble(2),
                reader.GetDouble(3),
                reader.GetDouble(4),
                reader.GetDouble(5),
                reader.GetDouble(6),
                reader.GetString(7)));
        }

        return results;
    }

    public async Task<IReadOnlyDictionary<string, HashSet<DateOnly>>> GetSessionDatesAsync(
        IReadOnlyList<string> symbols,
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken)
    {
        var sessions = symbols.ToDictionary(
            symbol => symbol.ToUpperInvariant(),
            _ => new HashSet<DateOnly>(),
            StringComparer.OrdinalIgnoreCase);
        if (symbols.Count == 0 || to < from)
        {
            return sessions;
        }

        if (symbols.Any(symbol => string.IsNullOrWhiteSpace(symbol) || symbol.Length > 32))
        {
            throw new ArgumentException("Invalid market symbols.", nameof(symbols));
        }

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        var parameterNames = symbols
            .Select((_, index) => "$symbol" + index)
            .ToArray();
        var symbolParameters = string.Join(", ", parameterNames);

        command.CommandText = $"""
            SELECT DISTINCT Symbol, substr(TimestampUtc, 1, 10)
            FROM MarketBars
            WHERE Symbol IN ({symbolParameters})
                AND substr(TimestampUtc, 1, 10) >= $from
                AND substr(TimestampUtc, 1, 10) <= $to
            ORDER BY Symbol, substr(TimestampUtc, 1, 10);
            """;
        command.Parameters.AddWithValue("$from", from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$to", to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        for (var index = 0; index < symbols.Count; index++)
        {
            command.Parameters.AddWithValue(
                parameterNames[index],
                symbols[index].ToUpperInvariant());
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var symbol = reader.GetString(0);
            if (DateOnly.TryParse(
                reader.GetString(1),
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var sessionDate)
                && sessions.TryGetValue(symbol, out var dates))
            {
                dates.Add(sessionDate);
            }
        }

        return sessions;
    }

    public async Task<IReadOnlyDictionary<string, MarketBarCoverage>> GetCoverageAsync(
        IReadOnlyList<string> symbols,
        CancellationToken cancellationToken)
    {
        if (symbols.Count == 0)
        {
            return new Dictionary<string, MarketBarCoverage>(
                StringComparer.OrdinalIgnoreCase);
        }

        if (symbols.Any(symbol => string.IsNullOrWhiteSpace(symbol) || symbol.Length > 32))
        {
            throw new ArgumentException("Invalid market symbols.", nameof(symbols));
        }

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        var parameterNames = symbols
            .Select((_, index) => "$symbol" + index)
            .ToArray();
        var symbolParameters = string.Join(", ", parameterNames);

        command.CommandText = $"""
            SELECT
                Symbol,
                MIN(substr(TimestampUtc, 1, 10)),
                MAX(substr(TimestampUtc, 1, 10))
            FROM MarketBars
            WHERE Symbol IN ({symbolParameters})
            GROUP BY Symbol;
            """;

        for (var index = 0; index < symbols.Count; index++)
        {
            command.Parameters.AddWithValue(
                parameterNames[index],
                symbols[index].ToUpperInvariant());
        }

        var coverage = new Dictionary<string, MarketBarCoverage>(
            StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            var symbol = reader.GetString(0);
            var firstDate = DateOnly.TryParse(
                reader.GetString(1),
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var first)
                    ? first
                    : (DateOnly?)null;
            var lastDate = DateOnly.TryParse(
                reader.GetString(2),
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var last)
                    ? last
                    : (DateOnly?)null;

            coverage[symbol] = new MarketBarCoverage(symbol, firstDate, lastDate);
        }

        return coverage;
    }

    private static string NormalizeProvider(string? provider)
    {
        return string.IsNullOrWhiteSpace(provider)
            ? "Unknown"
            : provider.Trim();
    }

    private static bool IsInvalidBar(MarketBarInput bar)
    {
        return string.IsNullOrWhiteSpace(bar.Symbol)
            || bar.Symbol.Length > 32
            || string.IsNullOrWhiteSpace(bar.Provider)
            || bar.Provider.Length > 64
            || bar.Open <= 0
            || bar.High < Math.Max(bar.Open, bar.Close)
            || bar.Low > Math.Min(bar.Open, bar.Close)
            || bar.Low <= 0
            || bar.Volume < 0
            || !double.IsFinite(bar.Open)
            || !double.IsFinite(bar.High)
            || !double.IsFinite(bar.Low)
            || !double.IsFinite(bar.Close)
            || !double.IsFinite(bar.Volume);
    }
}

