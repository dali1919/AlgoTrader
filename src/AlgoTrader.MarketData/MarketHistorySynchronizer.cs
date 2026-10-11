using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.MarketData;

public sealed class MarketHistorySynchronizer(
    AdoMarketBarRepository marketRepository,
    HistoricalSqliteStore historicalStore,
    IReadOnlyList<MarketDataAsset> assets,
    IEnumerable<IMarketHistoryProvider> providers,
    DateOnly initialHistoryStart,
    ILogger<MarketHistorySynchronizer> logger)
{
    private static readonly TimeSpan FreshnessWindow = TimeSpan.FromDays(4);
    private const int InitialCoverageToleranceDays = 7;
    private readonly IMarketHistoryProvider[] _providers = providers.ToArray();
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    public async Task<MarketHistorySyncResult> SynchronizeAsync(CancellationToken cancellationToken)
    {
        if (!await _syncGate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("A market history synchronization is already running.");
        }

        try
        {
            var targetDate = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(-1));
            var symbolIds = assets.Select(asset => asset.Id).ToArray();
            var coverage = await marketRepository.GetCoverageAsync(symbolIds, cancellationToken);
            var sessionDates = await marketRepository.GetSessionDatesAsync(
                symbolIds,
                initialHistoryStart,
                targetDate,
                cancellationToken);
            var expectedSessions = GetExpectedSessions(sessionDates, initialHistoryStart, targetDate);
            var pendingAssets = assets
                .Where(asset => NeedsHistory(
                    asset.Id,
                    coverage,
                    sessionDates,
                    expectedSessions,
                    targetDate))
                .ToList();

            if (pendingAssets.Count == 0)
            {
                return new MarketHistorySyncResult(0, 0, 0, [], []);
            }

            var providersUsed = new List<string>();
            var errors = new List<string>();
            var processedBars = 0;
            var newlyAddedRows = 0;
            var newlyAddedHistoricalRows = 0;

            foreach (var provider in _providers)
            {
                if (pendingAssets.Count == 0)
                {
                    break;
                }

                var mappedAssets = pendingAssets
                    .Where(asset => asset.ProviderSymbols.ContainsKey(provider.Name))
                    .ToArray();
                if (mappedAssets.Length == 0)
                {
                    continue;
                }

                try
                {
                    var earliestRequiredDate = mappedAssets
                        .Select(asset => GetRequiredStart(
                            asset.Id,
                            coverage,
                            sessionDates,
                            expectedSessions,
                            targetDate))
                        .Min();
                    var response = await provider.GetDailyBarsAsync(
                        new MarketHistoryRequest(mappedAssets, earliestRequiredDate, targetDate),
                        cancellationToken);
                    var accepted = response
                        .Where(bar => mappedAssets.Any(asset =>
                            string.Equals(asset.Id, bar.Symbol, StringComparison.OrdinalIgnoreCase)))
                        .Select(bar => bar with { Provider = provider.Name })
                        .ToArray();

                    if (accepted.Length > 0)
                    {
                        var persisted = await PersistMissingAsync(accepted, cancellationToken);
                        processedBars += accepted.Length;
                        newlyAddedRows += persisted.MarketRows;
                        newlyAddedHistoricalRows += persisted.HistoricalRows;
                        providersUsed.Add(provider.Name);
                    }

                    coverage = await marketRepository.GetCoverageAsync(symbolIds, cancellationToken);
                    sessionDates = await marketRepository.GetSessionDatesAsync(
                        symbolIds,
                        initialHistoryStart,
                        targetDate,
                        cancellationToken);
                    expectedSessions = GetExpectedSessions(sessionDates, initialHistoryStart, targetDate);

                    pendingAssets.RemoveAll(asset => !NeedsHistory(
                        asset.Id,
                        coverage,
                        sessionDates,
                        expectedSessions,
                        targetDate));
                    if (pendingAssets.Count > 0)
                    {
                        errors.Add(
                            $"{provider.Name} returned no complete history for: " +
                            string.Join(", ", pendingAssets.Select(asset => asset.Id)));
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogWarning(
                        exception,
                        "Historical market sync failed for provider {Provider}",
                        provider.Name);
                    errors.Add($"{provider.Name}: {exception.Message}");
                }
            }

            if (pendingAssets.Count > 0)
            {
                errors.Add(
                    "No configured historical provider supplied complete bars for: " +
                    string.Join(", ", pendingAssets.Select(asset => asset.Id)));
            }

            return new MarketHistorySyncResult(
                processedBars,
                newlyAddedRows,
                newlyAddedHistoricalRows,
                providersUsed.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                errors.ToArray());
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private bool NeedsHistory(
        string assetId,
        IReadOnlyDictionary<string, MarketBarCoverage> coverage,
        IReadOnlyDictionary<string, HashSet<DateOnly>> sessionDates,
        IReadOnlyList<DateOnly> expectedSessions,
        DateOnly targetDate)
    {
        if (!coverage.TryGetValue(assetId, out var value)
            || value.FirstDate is null
            || value.LastDate is null)
        {
            return true;
        }

        if (value.FirstDate.Value > initialHistoryStart.AddDays(InitialCoverageToleranceDays))
        {
            return true;
        }

        var assetSessions = sessionDates.TryGetValue(assetId, out var dates)
            ? dates
            : new HashSet<DateOnly>();
        if (expectedSessions.Any(session =>
                session >= initialHistoryStart
                && session <= targetDate
                && !assetSessions.Contains(session)))
        {
            return true;
        }

        var latestExpectedSession = expectedSessions.Count == 0
            ? (DateOnly?)null
            : expectedSessions[^1];
        if (latestExpectedSession is not null && value.LastDate.Value < latestExpectedSession.Value)
        {
            return true;
        }

        var latestUtc = value.LastDate.Value.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
        return DateTime.UtcNow - latestUtc > FreshnessWindow && value.LastDate.Value < targetDate;
    }

    private DateOnly GetRequiredStart(
        string assetId,
        IReadOnlyDictionary<string, MarketBarCoverage> coverage,
        IReadOnlyDictionary<string, HashSet<DateOnly>> sessionDates,
        IReadOnlyList<DateOnly> expectedSessions,
        DateOnly targetDate)
    {
        if (!coverage.TryGetValue(assetId, out var value)
            || value.FirstDate is null
            || value.LastDate is null
            || value.FirstDate.Value > initialHistoryStart.AddDays(InitialCoverageToleranceDays))
        {
            return initialHistoryStart;
        }

        var assetSessions = sessionDates.TryGetValue(assetId, out var dates)
            ? dates
            : new HashSet<DateOnly>();
        var firstMissingSession = expectedSessions.FirstOrDefault(session =>
            session >= initialHistoryStart
            && session <= targetDate
            && !assetSessions.Contains(session));
        if (firstMissingSession != default)
        {
            return firstMissingSession;
        }

        var overlapStart = value.LastDate.Value.AddDays(-5);
        return overlapStart < initialHistoryStart ? initialHistoryStart : overlapStart;
    }

    private static DateOnly[] GetExpectedSessions(
        IReadOnlyDictionary<string, HashSet<DateOnly>> sessionDates,
        DateOnly from,
        DateOnly to)
    {
        return sessionDates.Values
            .SelectMany(dates => dates)
            .Where(date => date >= from && date <= to)
            .Distinct()
            .OrderBy(date => date)
            .ToArray();
    }

    public async Task<MarketHistoryClearResult> ClearAsync(CancellationToken cancellationToken)
    {
        if (!await _syncGate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("A market history synchronization or cleanup is already running.");
        }

        try
        {
            var marketBarsDeleted = await marketRepository.DeleteAllAsync(cancellationToken);
            var historicalBarsDeleted = await historicalStore.DeleteAllBarsAsync(cancellationToken);
            return new MarketHistoryClearResult(marketBarsDeleted, historicalBarsDeleted);
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task<(int MarketRows, int HistoricalRows)> PersistMissingAsync(
        IReadOnlyList<MarketBarInput> bars,
        CancellationToken cancellationToken)
    {
        var marketRows = 0;
        var historicalRows = 0;

        foreach (var batch in bars.Chunk(2_000))
        {
            var dailyBars = batch
                .Select(NormalizeDailyBarTimestamp)
                .ToArray();
            marketRows += await marketRepository.InsertMissingAsync(dailyBars, cancellationToken);
            historicalRows += await historicalStore.InsertMissingBarsAsync(
                dailyBars.Select(ToHistoricalBar),
                cancellationToken);
        }

        return (marketRows, historicalRows);
    }

    private static HistoricalBar ToHistoricalBar(MarketBarInput bar)
    {
        return new HistoricalBar(
            bar.Symbol,
            bar.TimestampUtc,
            bar.Close,
            bar.Provider);
    }

    private static MarketBarInput NormalizeDailyBarTimestamp(MarketBarInput bar)
    {
        var sessionDate = DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime);
        var canonicalTimestamp = new DateTimeOffset(
            sessionDate.ToDateTime(TimeOnly.MaxValue),
            TimeSpan.Zero);
        return bar with
        {
            TimestampUtc = canonicalTimestamp
        };
    }
}
