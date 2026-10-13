using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.MarketData;

public sealed class MarketHistorySynchronizer(
    AdoMarketBarRepository marketRepository,
    IHistoricalStore historicalStore,
    IReadOnlyList<MarketDataAsset> assets,
    IEnumerable<IMarketHistoryProvider> providers,
    DateOnly initialHistoryStart,
    ILogger<MarketHistorySynchronizer> logger,
    InstrumentCatalogSnapshot? catalog = null)
{
    private static readonly TimeSpan FreshnessWindow = TimeSpan.FromDays(4);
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
            var coverageState = await ReadCoverageAsync(targetDate, cancellationToken);
            var coverage = coverageState.Boundaries;
            var coverageReport = coverageState.Coverage;
            var pendingAssets = assets
                .Where(asset => NeedsHistory(asset.Id, coverage, coverageReport, targetDate))
                .ToList();

            if (pendingAssets.Count == 0)
            {
                return new MarketHistorySyncResult(0, 0, 0, [], [], coverageReport);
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
                    .Where(asset => asset.ProviderSymbols.ContainsKey(provider.Name)
                        || asset.EffectiveProviderMappings?.Any(mapping => string.Equals(mapping.Provider, provider.Name, StringComparison.OrdinalIgnoreCase)) == true)
                    .ToArray();
                if (mappedAssets.Length == 0)
                {
                    continue;
                }

                try
                {
                    var earliestRequiredDate = mappedAssets
                        .Select(asset => GetRequiredStart(asset, coverage, coverageReport))
                        .Min();
                    var requests = catalog is null
                        ? new[] { new MarketHistoryRequest(mappedAssets, earliestRequiredDate, targetDate) }
                        : CatalogMarketHistoryRequests.Create(catalog, mappedAssets, provider.Name, earliestRequiredDate, targetDate);
                    var acceptedBars = new List<MarketBarInput>();
                    foreach (var request in requests)
                    {
                        var response = await provider.GetDailyBarsAsync(request, cancellationToken);
                        acceptedBars.AddRange(response.Where(bar => request.Assets.Any(asset =>
                            string.Equals(asset.Id, bar.Symbol, StringComparison.OrdinalIgnoreCase))
                            && DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime) >= request.From
                            && DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime) <= request.To)
                            .Select(bar =>
                            {
                                var asset = request.Assets.Single(item => string.Equals(item.Id, bar.Symbol, StringComparison.OrdinalIgnoreCase));
                                return bar with
                                {
                                    Provider = provider.Name,
                                    SourceInstrumentId = catalog is null ? null : asset.Instrument?.Id,
                                    SourceProviderSymbol = catalog is null ? null : asset.ProviderSymbols[provider.Name],
                                    CatalogVersionId = catalog?.Id
                                };
                            }));
                    }

                    var accepted = acceptedBars.ToArray();

                    if (accepted.Length > 0)
                    {
                        var persisted = await PersistMissingAsync(accepted, cancellationToken);
                        processedBars += accepted.Length;
                        newlyAddedRows += persisted.MarketRows;
                        newlyAddedHistoricalRows += persisted.HistoricalRows;
                        providersUsed.Add(provider.Name);
                    }

                    coverageState = await ReadCoverageAsync(targetDate, cancellationToken);
                    coverage = coverageState.Boundaries;
                    coverageReport = coverageState.Coverage;
                    pendingAssets.RemoveAll(asset =>
                        !NeedsHistory(asset.Id, coverage, coverageReport, targetDate));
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

            coverageState = await ReadCoverageAsync(targetDate, cancellationToken);
            coverageReport = coverageState.Coverage;

            return new MarketHistorySyncResult(
                processedBars,
                newlyAddedRows,
                newlyAddedHistoricalRows,
                providersUsed.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
                errors.ToArray(),
                coverageReport);
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task<(
        IReadOnlyDictionary<string, MarketBarCoverage> Boundaries,
        MarketAssetCoverage[] Coverage)> ReadCoverageAsync(
        DateOnly targetDate,
        CancellationToken cancellationToken)
    {
        var symbols = assets.Select(asset => asset.Id).ToArray();
        var boundaries = await marketRepository.GetCoverageAsync(symbols, cancellationToken);
        var sessionDates = await marketRepository.GetSessionDatesAsync(
            symbols,
            initialHistoryStart,
            targetDate,
            cancellationToken);
        var coverage = MarketCoverageEvaluator.Evaluate(
            assets,
            sessionDates,
            boundaries,
            initialHistoryStart,
            targetDate);

        return (boundaries, coverage);
    }

    private bool NeedsHistory(
        string assetId,
        IReadOnlyDictionary<string, MarketBarCoverage> boundaries,
        IReadOnlyList<MarketAssetCoverage> coverage,
        DateOnly targetDate)
    {
        if (!boundaries.TryGetValue(assetId, out var value)
            || value.FirstDate is null
            || value.LastDate is null)
        {
            return true;
        }

        var assetCoverage = coverage.FirstOrDefault(item =>
            string.Equals(item.Symbol, assetId, StringComparison.OrdinalIgnoreCase));
        if (assetCoverage is null || !assetCoverage.IsComplete)
        {
            return true;
        }

        var latestUtc = value.LastDate.Value.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
        return DateTime.UtcNow - latestUtc > FreshnessWindow && value.LastDate.Value < targetDate;
    }

    private DateOnly GetRequiredStart(
        MarketDataAsset asset,
        IReadOnlyDictionary<string, MarketBarCoverage> boundaries,
        IReadOnlyList<MarketAssetCoverage> coverage)
    {
        var assetCoverage = coverage.FirstOrDefault(item =>
            string.Equals(item.Symbol, asset.Id, StringComparison.OrdinalIgnoreCase));
        if (assetCoverage is not null && assetCoverage.MissingSessions.Length > 0)
        {
            return assetCoverage.MissingSessions[0];
        }

        var requestedStart = asset.HistoryAvailableFrom is { } historyStart &&
            historyStart > initialHistoryStart
                ? historyStart
                : initialHistoryStart;
        if (assetCoverage is { IsComplete: false } ||
            !boundaries.TryGetValue(asset.Id, out var value) ||
            value.FirstDate is null ||
            value.LastDate is null)
        {
            return requestedStart;
        }

        var overlapStart = value.LastDate.Value.AddDays(-5);
        return overlapStart < requestedStart ? requestedStart : overlapStart;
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
