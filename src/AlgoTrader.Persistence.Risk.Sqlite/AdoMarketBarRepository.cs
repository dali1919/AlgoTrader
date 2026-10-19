using System.Data;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

using AlgoTrader.Domain;
using AlgoTrader.Application;

namespace AlgoTrader.Infrastructure;

public sealed class AdoMarketBarRepository(
    string connectionString,
    ILogger<AdoMarketBarRepository> log,
    TimeProvider? clock = null) : AlgoTrader.Application.Ports.IMarketBarRepository
{
    private readonly MarketRevisionJournal _revisionJournal = new(connectionString);
    private readonly MarketAdjustedCloseSchema _adjustedCloseSchema = new(connectionString);

    public Task<NativeMarketObservation[]> ReadNativeObservationsAsync(string symbol, DateTimeOffset fromUtc,
        DateTimeOffset cutoff, string temporalMode, CancellationToken cancellationToken) =>
        new SqliteMarketObservationReader(connectionString).ReadObservationsAsync(symbol, fromUtc, cutoff, temporalMode, cancellationToken);

    // Single writer transaction and prepared parameterized command. SQLite WAL permits concurrent readers.
    public Task<MarketBarRevision[]> ReadRevisionsAsync(string symbol, DateTimeOffset knownBy, CancellationToken cancellationToken,
        DateTimeOffset? earliestBar = null)
    {
        return _revisionJournal.ReadAsync(symbol, knownBy, earliestBar, cancellationToken);
    }

    public async Task<int> UpsertAsync(
        IReadOnlyList<MarketBarInput> bars,
        CancellationToken cancellationToken)
    {
        return (await UpsertWithResultAsync(bars, cancellationToken)).Affected;
    }

    public Task<MarketBarWriteResult> UpsertWithResultAsync(IReadOnlyList<MarketBarInput> bars, CancellationToken cancellationToken) =>
        WriteBarsAsync(bars, insertOnly: false, cancellationToken);

    public async Task<int> InsertMissingAsync(
        IReadOnlyList<MarketBarInput> bars,
        CancellationToken cancellationToken)
    {
        return (await WriteBarsAsync(bars, insertOnly: true, cancellationToken)).Inserted;
    }

    private async Task<MarketBarWriteResult> WriteBarsAsync(
        IReadOnlyList<MarketBarInput> bars,
        bool insertOnly,
        CancellationToken cancellationToken)
    {
        if (bars.Count > 100_000)
        {
            throw new ArgumentOutOfRangeException(nameof(bars));
        }

        var latestAllowed = (clock ?? TimeProvider.System).GetUtcNow().AddMinutes(5);
        foreach (var bar in bars)
        {
            if (IsInvalidBar(bar) || bar.TimestampUtc > latestAllowed)
            {
                throw new ArgumentException("Invalid OHLCV bar");
            }
        }

        if (bars.GroupBy(bar => (bar.Symbol.ToUpperInvariant(), bar.TimestampUtc.UtcDateTime.Ticks, bar.Provider.Trim().ToUpperInvariant()))
            .Any(group => group.Select(MarketRevisionJournal.Fingerprint).Distinct(StringComparer.Ordinal).Count() > 1))
        {
            throw new ArgumentException("Conflicting observations for the same provider and market bar in one batch.");
        }

        await _revisionJournal.InitializeAsync(cancellationToken);
        await _adjustedCloseSchema.InitializeAsync(cancellationToken);
        var connectionOptions = new SqliteConnectionStringBuilder(connectionString) { ForeignKeys = true };
        await using var connection = new SqliteConnection(connectionOptions.ToString());
        await connection.OpenAsync(cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        await using var revisionCommand = MarketRevisionJournal.CreateAppendCommand(connection, (SqliteTransaction)transaction);
        command.CommandText = """
                INSERT INTO MarketBars (
                    Symbol, TimestampUtc, Open, High, Low, Close, Volume, Provider, AdjustedClose, AdjustedCloseBasis)
                VALUES (
                    $symbol, $timestamp, $open, $high, $low, $close, $volume, $provider, $adjustedClose, $adjustedCloseBasis)
                ON CONFLICT(Symbol, TimestampUtc) DO NOTHING;
                """;

        var symbolParameter = command.Parameters.Add("$symbol", SqliteType.Text);
        var timestampParameter = command.Parameters.Add("$timestamp", SqliteType.Text);
        var openParameter = command.Parameters.Add("$open", SqliteType.Real);
        var highParameter = command.Parameters.Add("$high", SqliteType.Real);
        var lowParameter = command.Parameters.Add("$low", SqliteType.Real);
        var closeParameter = command.Parameters.Add("$close", SqliteType.Real);
        var volumeParameter = command.Parameters.Add("$volume", SqliteType.Real);
        var providerParameter = command.Parameters.Add("$provider", SqliteType.Text);
        var adjustedCloseParameter = command.Parameters.Add("$adjustedClose", SqliteType.Real);
        var adjustedCloseBasisParameter = command.Parameters.Add("$adjustedCloseBasis", SqliteType.Text);

        command.Prepare();
        await using var updateCommand = connection.CreateCommand();
        updateCommand.Transaction = (SqliteTransaction)transaction;
        updateCommand.CommandText = """
            UPDATE MarketBars SET Open=$open, High=$high, Low=$low, Close=$close, Volume=$volume, Provider=$provider,
                AdjustedClose=$adjustedClose, AdjustedCloseBasis=$adjustedCloseBasis
            WHERE Symbol=$symbol AND TimestampUtc=$timestamp
                AND (Open IS NOT $open OR High IS NOT $high OR Low IS NOT $low
                    OR Close IS NOT $close OR Volume IS NOT $volume OR Provider IS NOT $provider
                    OR AdjustedClose IS NOT $adjustedClose OR AdjustedCloseBasis IS NOT $adjustedCloseBasis);
            """;
        foreach (SqliteParameter parameter in command.Parameters)
        {
            updateCommand.Parameters.Add(parameter.ParameterName, parameter.SqliteType);
        }
        updateCommand.Prepare();
        var insertedRows = 0;
        var updatedRows = 0;
        var capturedTicks = (clock ?? TimeProvider.System).GetUtcNow().UtcTicks;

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
            adjustedCloseParameter.Value = (object?)bar.AdjustedClose ?? DBNull.Value;
            adjustedCloseBasisParameter.Value = (object?)bar.AdjustedCloseBasis ?? DBNull.Value;
            await MarketRevisionJournal.AppendAsync(revisionCommand, bar, capturedTicks, cancellationToken);

            // Classify under the same write transaction; no racy pre-read or update of an exact replay.
            var inserted = await command.ExecuteNonQueryAsync(cancellationToken);
            insertedRows += inserted;
            if (inserted == 0 && !insertOnly)
            {
                foreach (SqliteParameter parameter in command.Parameters)
                {
                    updateCommand.Parameters[parameter.ParameterName].Value = parameter.Value;
                }
                updatedRows += await updateCommand.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        var result = new MarketBarWriteResult(insertedRows, updatedRows, bars.Count - insertedRows - updatedRows);
        log.LogInformation("Processed {BarCount} OHLCV rows; {InsertedRows} inserted, {UpdatedRows} updated, {UnchangedRows} unchanged",
            bars.Count, result.Inserted, result.Updated, result.Unchanged);
        return result;
    }

    public async Task<int> DeleteAllAsync(CancellationToken cancellationToken)
    {
        await _revisionJournal.InitializeAsync(cancellationToken);
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqliteTransaction)transaction;
        command.CommandText = "DELETE FROM MarketBars;";

        var deletedRows = await command.ExecuteNonQueryAsync(cancellationToken);
        command.CommandText = MarketRevisionSql.DeleteAllSql;
        await command.ExecuteNonQueryAsync(cancellationToken);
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

        await _adjustedCloseSchema.InitializeAsync(cancellationToken);
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT Symbol, TimestampUtc, Open, High, Low, Close, Volume, Provider, AdjustedClose, AdjustedCloseBasis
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
                reader.GetString(7),
                AdjustedClose: reader.IsDBNull(8) ? null : reader.GetDouble(8),
                AdjustedCloseBasis: reader.IsDBNull(9) ? null : reader.GetString(9)));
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
            || bar.BarSize != "1d"
            || bar.Adjustment is not ("Unspecified" or "Raw" or "SplitAdjusted" or "DividendAdjusted" or "SplitAndDividendAdjusted" or "TotalReturn")
            || ((bar.SourceInstrumentId is not null || bar.SourceProviderSymbol is not null || bar.CatalogVersionId is not null)
                && (string.IsNullOrWhiteSpace(bar.SourceInstrumentId) || string.IsNullOrWhiteSpace(bar.SourceProviderSymbol)
                    || string.IsNullOrWhiteSpace(bar.CatalogVersionId)))
            || bar.Open <= 0
            || bar.High < Math.Max(bar.Open, bar.Close)
            || bar.Low > Math.Min(bar.Open, bar.Close)
            || bar.Low <= 0
            || bar.Volume < 0
            || !double.IsFinite(bar.Open)
            || !double.IsFinite(bar.High)
            || !double.IsFinite(bar.Low)
            || !double.IsFinite(bar.Close)
            || !double.IsFinite(bar.Volume)
            || (bar.AdjustmentVintage is not null && (bar.AdjustedClose is null || !bar.AdjustmentVintage.IsValid()))
            || (bar.AdjustedClose is null
                ? bar.AdjustedCloseBasis is not null
                : !double.IsFinite(bar.AdjustedClose.Value) || bar.AdjustedClose <= 0
                    || bar.AdjustedCloseBasis is not ("SplitAdjusted" or "SplitAndDividendAdjusted"));
    }
}

