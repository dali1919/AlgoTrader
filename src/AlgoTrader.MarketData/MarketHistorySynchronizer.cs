using System.Text.Json;
using AlgoTrader.Application;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.MarketData;

public sealed class MarketHistorySynchronizer(
    IMarketBarRepository marketRepository,
    IHistoricalStore historicalStore,
    IReadOnlyList<MarketDataAsset> assets,
    IEnumerable<IMarketHistoryProvider> providers,
    DateOnly initialHistoryStart,
    ILogger<MarketHistorySynchronizer> logger,
    InstrumentCatalogSnapshot? catalog = null,
    ITradingCalendarStore? calendarStore = null,
    IMarketBarRejectionStore? rejectionStore = null,
    TimeProvider? clock = null,
    IMarketHistoryProbeStore? probeStore = null)
{
    private readonly Dictionary<string, string> _sourceWarnings = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _deferredUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private static readonly TimeSpan FreshnessWindow = TimeSpan.FromDays(4);
    private readonly IMarketHistoryProvider[] _providers = providers.ToArray();
    private readonly SemaphoreSlim _syncGate = new(1, 1);

    public async Task<MarketHistorySyncResult> SynchronizeAsync(CancellationToken cancellationToken)
    {
        if (!await _syncGate.WaitAsync(0, cancellationToken))
        {
            throw new AlgoTrader.Application.OperationInProgressException("A market history synchronization is already running.");
        }

        try
        {
            _deferredUntil.Clear();
            _sourceWarnings.Clear();
            var targetDate = DateOnly.FromDateTime(_clock.GetUtcNow().UtcDateTime.AddDays(-1));
            var quarantinedBars = await QuarantineExistingAsync(targetDate, cancellationToken);
            var reconciled = await ReconcileHistoricalAsync(targetDate, cancellationToken);
            var coverageState = await ReadCoverageAsync(targetDate, cancellationToken);
            var coverage = coverageState.Boundaries;
            var coverageReport = coverageState.Coverage;
            var pendingAssets = assets
                .Where(asset => NeedsHistory(asset.Id, coverage, coverageReport, targetDate))
                .ToList();

            if (pendingAssets.Count == 0)
            {
                return new MarketHistorySyncResult(0, 0, reconciled.Added, [], [], coverageReport, reconciled.Repaired, quarantinedBars);
            }

            var providersUsed = new List<string>();
            var errors = new List<string>();
            var processedBars = 0;
            var newlyAddedRows = 0;
            var newlyAddedHistoricalRows = reconciled.Added;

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
                    var calendars = new Dictionary<string, TradingCalendarKnowledge?>();
                    foreach (var asset in mappedAssets)
                    {
                        calendars[asset.Id] = await ReadCalendarKnowledgeAsync(asset, targetDate, cancellationToken);
                    }
                    var providerCoverage = await ReadProviderCoverageAsync(mappedAssets, provider.Name, coverage, coverageReport, targetDate, cancellationToken);
                    var sourceRequests = await PlanRequestsAsync(mappedAssets, provider, providerCoverage.Boundaries, providerCoverage.Coverage, targetDate, cancellationToken);
                    foreach (var request in sourceRequests.SelectMany(SplitRequest))
                    {
                        var response = await provider.GetDailyBarsAsync(request, cancellationToken);
                        var acceptedBars = response.Where(bar => request.Assets.Any(asset =>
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
                            }).ToArray();
                        var accepted = new List<MarketBarInput>();
                        foreach (var bar in acceptedBars)
                        {
                            var asset = request.Assets.Single(item => string.Equals(item.Id, bar.Symbol, StringComparison.OrdinalIgnoreCase));
                            var calendar = calendars[asset.Id];
                            var date = DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime);
                            if (calendar?.RejectionReason(date, _clock.GetUtcNow()) is { } reason)
                            {
                                if (rejectionStore is null)
                                {
                                    throw new InvalidOperationException("A durable quarantine store is required to reject off-calendar bars.");
                                }
                                await rejectionStore.SaveAsync(new(bar, reason, _clock.GetUtcNow()), cancellationToken);
                                quarantinedBars++;
                                continue;
                            }
                            accepted.Add(bar);
                        }
                        if (accepted.Count > 0)
                        {
                            // Commit each bounded window so a later network failure does not lose earlier progress.
                            processedBars += accepted.Count;
                            providersUsed.Add(provider.Name);
                            await PersistMissingAsync(accepted,
                                count => newlyAddedRows += count,
                                count => newlyAddedHistoricalRows += count,
                                cancellationToken);
                        }
                        await RecordEmptyPrefixesAsync(request, provider.Name, accepted, cancellationToken);
                    }

                    coverageState = await ReadCoverageAsync(targetDate, cancellationToken);
                    coverage = coverageState.Boundaries;
                    coverageReport = coverageState.Coverage;
                    pendingAssets.RemoveAll(asset =>
                        !NeedsHistory(asset.Id, coverage, coverageReport, targetDate));
                    var sourceCoverage = await ReadProviderCoverageAsync(mappedAssets, provider.Name, coverage, coverageReport, targetDate, cancellationToken);
                    var incomplete = pendingAssets.Where(asset => asset.PriceReconciliation?.MinimumProviderCount is not > 1
                        || NeedsHistory(asset.Id, sourceCoverage.Boundaries, sourceCoverage.Coverage, targetDate)).ToArray();
                    if (incomplete.Length > 0)
                    {
                        errors.Add(
                            $"{provider.Name} returned no complete history for: " +
                            string.Join(", ", incomplete.Select(asset => asset.Id)));
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogWarning(
                        "Historical market sync failed for provider {Provider} with {ExceptionType}",
                        provider.Name,
                        exception.GetType().Name);
                    errors.Add($"{provider.Name}: {exception.GetType().Name}");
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
                coverageReport,
                reconciled.Repaired,
                quarantinedBars);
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
        var referenceCalendars = new Dictionary<string, HashSet<DateOnly>>(StringComparer.OrdinalIgnoreCase);
        var referenceDates = new Dictionary<string, HashSet<DateOnly>>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in assets)
        {
            var calendar = await ReadCalendarKnowledgeAsync(asset, targetDate, cancellationToken);
            if (calendar is not null)
            {
                referenceCalendars[asset.TradingCalendarId] = calendar.CompletedSessions(_clock.GetUtcNow());
                referenceDates[asset.TradingCalendarId] = calendar.KnownDates;
            }
        }
        var coverage = MarketCoverageEvaluator.Evaluate(
            assets,
            sessionDates,
            boundaries,
            initialHistoryStart,
            targetDate,
            referenceCalendars,
            referenceDates);
        for (var index = 0; index < coverage.Length; index++)
        {
            var item = coverage[index];
            var riskBars = await ReadRiskAsync(item.Symbol, targetDate, cancellationToken);
            var historical = (await historicalStore.BarsAsync(item.Symbol, EndOfDay(targetDate).AddTicks(1), cancellationToken))
                .Where(bar => DateOnly.FromDateTime(bar.Timestamp.UtcDateTime) >= item.RequestedFrom).ToArray();
            var riskDates = riskBars.Select(bar => DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime)).ToHashSet();
            var missingRisk = historical.Select(bar => DateOnly.FromDateTime(bar.Timestamp.UtcDateTime))
                .Where(date => !riskDates.Contains(date)).Distinct().Order().ToArray();
            var historicalByTimestamp = historical.ToDictionary(bar => bar.Timestamp);
            var reconciled = missingRisk.Length == 0 && riskBars.Count == historical.Length && riskBars.All(bar => historicalByTimestamp.TryGetValue(bar.TimestampUtc, out var history)
                && history.Close == bar.Close && history.Provider == bar.Provider);
            var independentMissing = Array.Empty<DateOnly>();
            var asset = assets.Single(row => string.Equals(row.Id, item.Symbol, StringComparison.OrdinalIgnoreCase));
            if (asset.PriceReconciliation?.MinimumProviderCount is > 1 and var minimum)
            {
                var native = await ReadEligibleSourceRowsAsync(asset, targetDate, cancellationToken);
                var independentDates = native.GroupBy(row => DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime))
                    .Where(group => group.Select(row => row.Provider).Distinct(StringComparer.OrdinalIgnoreCase).Count() >= minimum)
                    .Select(group => group.Key).ToHashSet();
                var expected = referenceCalendars.TryGetValue(asset.TradingCalendarId, out var calendarSessions)
                    ? calendarSessions : riskDates.Concat(item.MissingSessions).ToHashSet();
                independentMissing = expected.Where(day => day >= item.RequestedFrom && day <= targetDate
                    && !independentDates.Contains(day)).Order().ToArray();
            }
            coverage[index] = item with
            {
                MissingSessions = item.MissingSessions.Concat(independentMissing).Distinct().Order().ToArray(),
                ProjectionMissingSessions = missingRisk,
                ProjectionsReconciled = reconciled,
                IsComplete = item.IsComplete && reconciled && independentMissing.Length == 0,
                Warnings = [.. item.Warnings,
                    .. (independentMissing.Length == 0 ? Array.Empty<string>() : [$"Independent provider coverage is missing for {independentMissing.Length} session(s)."]),
                    .. (_sourceWarnings.TryGetValue(item.Symbol, out var sourceWarning) ? new[] { sourceWarning } : Array.Empty<string>()),
                    .. (reconciled ? Array.Empty<string>() : ["Risk and historical projections are not reconciled."]),
                    .. (_deferredUntil.TryGetValue(item.Symbol, out var retryAfter)
                        ? new[] { $"Previously searched empty source prefix deferred until {retryAfter:O}; availability is not certified." }
                        : Array.Empty<string>())]
            };
        }
        return (boundaries, coverage);
    }

    private async Task<NativeMarketObservation[]> ReadEligibleSourceRowsAsync(MarketDataAsset asset, DateOnly targetDate, CancellationToken cancellationToken)
    {
        var rows = await marketRepository.ReadNativeObservationsAsync(asset.Id,
            new(initialHistoryStart.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), EndOfDay(targetDate),
            "HistoricalReconstruction", cancellationToken);
        return rows.Where(row => row.RecordedAtUtc <= _clock.GetUtcNow() && row.BarSize == "1d"
            && (asset.ProviderSymbols.Keys.Contains(row.Provider, StringComparer.OrdinalIgnoreCase)
                || asset.EffectiveProviderMappings?.Any(mapping => string.Equals(mapping.Provider, row.Provider, StringComparison.OrdinalIgnoreCase)) == true)
            && (catalog is null || row.CatalogVersionId == catalog.Id
                && catalog.Bindings.Any(binding => string.Equals(binding.ResearchAssetId, asset.Id, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(binding.InstrumentId, row.InstrumentId, StringComparison.OrdinalIgnoreCase)
                    && InstrumentCatalog.Includes(binding.ValidFrom, binding.ValidTo, DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime)))
                && catalog.ProviderMappings.Any(mapping => string.Equals(mapping.Provider, row.Provider, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(mapping.InstrumentId, row.InstrumentId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(mapping.ProviderSymbol, row.SourceProviderSymbol, StringComparison.OrdinalIgnoreCase)
                    && InstrumentCatalog.Includes(mapping.ValidFrom, mapping.ValidTo, DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime)))))
            .ToArray();
    }

    private async Task<(IReadOnlyDictionary<string, MarketBarCoverage> Boundaries, MarketAssetCoverage[] Coverage)> ReadProviderCoverageAsync(
        MarketDataAsset[] mappedAssets, string provider, IReadOnlyDictionary<string, MarketBarCoverage> boundaries,
        MarketAssetCoverage[] coverage, DateOnly targetDate, CancellationToken cancellationToken)
    {
        var resultBoundaries = boundaries.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.OrdinalIgnoreCase);
        var resultCoverage = coverage.ToArray();
        foreach (var asset in mappedAssets.Where(asset => asset.PriceReconciliation?.MinimumProviderCount is > 1))
        {
            var rows = (await ReadEligibleSourceRowsAsync(asset, targetDate, cancellationToken))
                .Where(row => string.Equals(row.Provider, provider, StringComparison.OrdinalIgnoreCase)).ToArray();
            var dates = rows.Select(row => DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime)).ToHashSet();
            resultBoundaries[asset.Id] = new(asset.Id, dates.Count == 0 ? null : dates.Min(), dates.Count == 0 ? null : dates.Max());
            var calendar = await ReadCalendarKnowledgeAsync(asset, targetDate, cancellationToken);
            var calendars = calendar is null ? null : new Dictionary<string, HashSet<DateOnly>> { [asset.TradingCalendarId] = calendar.CompletedSessions(_clock.GetUtcNow()) };
            var known = calendar is null ? null : new Dictionary<string, HashSet<DateOnly>> { [asset.TradingCalendarId] = calendar.KnownDates };
            var source = MarketCoverageEvaluator.Evaluate([asset], new Dictionary<string, HashSet<DateOnly>> { [asset.Id] = dates },
                resultBoundaries, initialHistoryStart, targetDate, calendars, known, catalog).Single();
            var index = Array.FindIndex(resultCoverage, item => string.Equals(item.Symbol, asset.Id, StringComparison.OrdinalIgnoreCase));
            resultCoverage[index] = source;
        }
        return (resultBoundaries, resultCoverage);
    }

    private bool NeedsHistory(
        string assetId,
        IReadOnlyDictionary<string, MarketBarCoverage> boundaries,
        IReadOnlyList<MarketAssetCoverage> coverage,
        DateOnly targetDate)
    {
        var verified = coverage.FirstOrDefault(item => string.Equals(item.Symbol, assetId, StringComparison.OrdinalIgnoreCase));
        if (verified is { HasReferenceCalendar: true, IsComplete: true })
        {
            return false;
        }
        if (!boundaries.TryGetValue(assetId, out var value)
            || value.FirstDate is null
            || value.LastDate is null)
        {
            return true;
        }

        var assetCoverage = coverage.FirstOrDefault(item =>
            string.Equals(item.Symbol, assetId, StringComparison.OrdinalIgnoreCase));
        if (assetCoverage is null || !assetCoverage.ProjectionsReconciled || assetCoverage.MissingSessions.Length > 0
            || assetCoverage.HasReferenceCalendar && !assetCoverage.IsComplete
            || value.FirstDate.Value.DayNumber - assetCoverage.RequestedFrom.DayNumber > 7)
        {
            return true;
        }
        if (assetCoverage.HasReferenceCalendar)
        {
            return false;
        }

        var latestUtc = value.LastDate.Value.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc);
        return _clock.GetUtcNow().UtcDateTime - latestUtc > FreshnessWindow && value.LastDate.Value < targetDate;
    }

    private DateOnly GetRequiredStart(
        MarketDataAsset asset,
        IReadOnlyDictionary<string, MarketBarCoverage> boundaries,
        IReadOnlyList<MarketAssetCoverage> coverage)
    {
        var assetCoverage = coverage.FirstOrDefault(item =>
            string.Equals(item.Symbol, asset.Id, StringComparison.OrdinalIgnoreCase));
        var requestedStart = asset.HistoryAvailableFrom is { } historyStart &&
            historyStart > initialHistoryStart
                ? historyStart
                : initialHistoryStart;
        if (boundaries.TryGetValue(asset.Id, out var existing) && existing.FirstDate is { } first
            && first.DayNumber - requestedStart.DayNumber > 7)
        {
            return requestedStart;
        }
        if (assetCoverage is { HasReferenceCalendar: true, ReferenceCalendarComplete: false }
            && (!boundaries.TryGetValue(asset.Id, out var partialBoundary) || partialBoundary.FirstDate is null))
        {
            // Known missing sessions must not hide an older, still unsearched prefix.
            return requestedStart;
        }
        var missing = assetCoverage is null ? [] : assetCoverage.MissingSessions
            .Concat(assetCoverage.ProjectionMissingSessions ?? []).Order().ToArray();
        if (missing.Length > 0)
        {
            return missing[0];
        }
        if (assetCoverage is { HasReferenceCalendar: true, IsComplete: false } ||
            !boundaries.TryGetValue(asset.Id, out var value) ||
            value.FirstDate is null ||
            value.LastDate is null)
        {
            return requestedStart;
        }

        var overlapStart = value.LastDate.Value.AddDays(-5);
        return overlapStart < requestedStart ? requestedStart : overlapStart;
    }

    private static DateTimeOffset EndOfDay(DateOnly day) =>
        new(day.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero);

    private async Task<TradingCalendarKnowledge?> ReadCalendarKnowledgeAsync(MarketDataAsset asset, DateOnly targetDate, CancellationToken cancellationToken)
    {
        if (calendarStore is null)
        {
            return null;
        }
        var snapshots = await calendarStore.GetIntersectingAsync(asset.TradingCalendarId, initialHistoryStart, targetDate, cancellationToken);
        return snapshots.Count == 0 ? null : new TradingCalendarKnowledge(snapshots, initialHistoryStart, targetDate);
    }

    private async Task<IReadOnlyList<MarketBarInput>> ReadRiskAsync(string symbol, DateOnly targetDate, CancellationToken cancellationToken)
    {
        var bars = await marketRepository.ReadAsync(symbol,
            new(initialHistoryStart.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero), EndOfDay(targetDate), 100000, cancellationToken);
        if (bars.Count == 100000)
        {
            throw new InvalidDataException("Risk reconciliation exceeds the daily-bar profile; coverage cannot be certified.");
        }
        return bars;
    }

    private async Task<int> QuarantineExistingAsync(DateOnly targetDate, CancellationToken cancellationToken)
    {
        var rejected = 0;
        foreach (var asset in assets)
        {
            var calendar = await ReadCalendarKnowledgeAsync(asset, targetDate, cancellationToken);
            if (calendar is null)
            {
                continue;
            }
            var risk = await ReadRiskAsync(asset.Id, targetDate, cancellationToken);
            var invalid = risk.Where(bar => calendar.RejectionReason(DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime), _clock.GetUtcNow()) is not null).ToArray();
            if (invalid.Length > 0 && rejectionStore is null)
            {
                throw new InvalidOperationException("A durable quarantine store is required to reject existing off-calendar bars.");
            }
            foreach (var bar in invalid)
            {
                await rejectionStore!.SaveAsync(new(bar, calendar.RejectionReason(DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime), _clock.GetUtcNow())!, _clock.GetUtcNow()), cancellationToken);
                rejected++;
            }
            // Historical quarantine is independently retryable if the process stops after the Risk commit.
            var historical = await historicalStore.BarsAsync(asset.Id, EndOfDay(targetDate).AddTicks(1), cancellationToken);
            var invalidHistorical = historical.Where(bar => DateOnly.FromDateTime(bar.Timestamp.UtcDateTime) >= initialHistoryStart
                && calendar.RejectionReason(DateOnly.FromDateTime(bar.Timestamp.UtcDateTime), _clock.GetUtcNow()) is not null).ToArray();
            if (invalidHistorical.Length > 0)
            {
                foreach (var group in invalidHistorical.GroupBy(bar => calendar.RejectionReason(DateOnly.FromDateTime(bar.Timestamp.UtcDateTime), _clock.GetUtcNow())))
                {
                    await historicalStore.QuarantineBarsAsync(group, group.Key!, cancellationToken);
                }
            }
        }
        return rejected;
    }

    private async Task<(int Added, int Repaired)> ReconcileHistoricalAsync(DateOnly targetDate, CancellationToken cancellationToken)
    {
        var added = 0;
        var repaired = 0;
        foreach (var asset in assets)
        {
            var risk = await ReadRiskAsync(asset.Id, targetDate, cancellationToken);
            var history = (await historicalStore.BarsAsync(asset.Id, EndOfDay(targetDate).AddTicks(1), cancellationToken))
                .ToDictionary(bar => bar.Timestamp);
            var missing = risk.Where(bar => !history.ContainsKey(bar.TimestampUtc)).Select(ToHistoricalBar).ToArray();
            added += await historicalStore.InsertMissingBarsAsync(missing, cancellationToken);
            var changed = risk.Where(bar => history.TryGetValue(bar.TimestampUtc, out var prior)
                && (prior.Close != bar.Close || prior.Provider != bar.Provider)).Select(ToHistoricalBar).ToArray();
            await historicalStore.UpsertBarsAsync(changed, cancellationToken);
            repaired += missing.Length + changed.Length;
        }
        return (added, repaired);
    }

    private static IEnumerable<MarketHistoryRequest> SplitRequest(MarketHistoryRequest request)
    {
        // Bound both dimensions: adapter asset caps and daily output caps are independent.
        foreach (var batch in request.Assets.Chunk(20))
        {
            var from = request.From;
            while (from <= request.To)
            {
                var to = request.To.DayNumber - from.DayNumber >= 3650 ? from.AddDays(3649) : request.To;
                yield return request with
                {
                    Assets = batch,
                    From = from,
                    To = to
                };
                if (to == request.To)
                {
                    break;
                }
                from = to.AddDays(1);
            }
        }
    }

    private async Task<MarketHistoryRequest[]> PlanRequestsAsync(
        MarketDataAsset[] mappedAssets, IMarketHistoryProvider provider,
        IReadOnlyDictionary<string, MarketBarCoverage> boundaries,
        IReadOnlyList<MarketAssetCoverage> coverage, DateOnly targetDate, CancellationToken cancellationToken)
    {
        var starts = new List<(MarketDataAsset Asset, DateOnly From)>();
        foreach (var asset in mappedAssets)
        {
            if (asset.PriceReconciliation?.MinimumProviderCount is > 1
                && !NeedsHistory(asset.Id, boundaries, coverage, targetDate))
            {
                continue;
            }
            var from = GetRequiredStart(asset, boundaries, coverage);
            if (provider.EarliestRequestDate is { } floor && from < floor)
            {
                _sourceWarnings[asset.Id] = $"{provider.Name} request policy begins {floor:yyyy-MM-dd}; earlier requested history remains unverified.";
                from = floor;
            }
            if (from > targetDate)
            {
                continue;
            }
            if (probeStore is not null)
            {
                var probes = (await probeStore.ReadAsync(ProbeKey(asset, provider.Name), cancellationToken))
                    .Where(probe => probe.RetryAfterUtc > _clock.GetUtcNow()).ToArray();
                if (probes.Length > 0)
                {
                    _deferredUntil[asset.Id] = probes.Max(probe => probe.RetryAfterUtc);
                    var item = coverage.Single(row => row.Symbol == asset.Id);
                    var first = boundaries.TryGetValue(asset.Id, out var boundary) ? boundary.FirstDate : null;
                    var prefixEnd = first is { } firstDate ? firstDate.AddDays(-1) : targetDate;
                    var unsearched = FirstUnsearched(from, prefixEnd, probes);
                    if (unsearched is null)
                    {
                        var missing = item.MissingSessions.Concat(item.ProjectionMissingSessions ?? [])
                            .Where(day => first is null || day >= first).Order().ToArray();
                        if (missing.Length > 0)
                        {
                            from = missing[0];
                        }
                        else if (boundary?.LastDate is { } last && last < targetDate)
                        {
                            from = last.AddDays(-5);
                            if (first is { } firstAvailable && from < firstAvailable)
                            {
                                from = firstAvailable;
                            }
                        }
                        else
                        {
                            continue;
                        }
                    }
                    else
                    {
                        from = unsearched.Value;
                    }
                }
            }
            starts.Add((asset, from));
        }
        var windows = new List<(MarketDataAsset Asset, DateOnly From, DateOnly To)>();
        foreach (var (asset, from) in starts)
        {
            var calendar = await ReadCalendarKnowledgeAsync(asset, targetDate, cancellationToken);
            var known = calendar?.KnownDates;
            var sessions = calendar?.CompletedSessions(_clock.GetUtcNow());
            var item = coverage.Single(row => row.Symbol == asset.Id);
            if (calendar is null || item.ReferenceCalendarComplete ||
                !boundaries.TryGetValue(asset.Id, out var stored) || stored.FirstDate is null)
            {
                windows.Add((asset, from, targetDate));
                continue;
            }
            var missing = item.MissingSessions.Concat(item.ProjectionMissingSessions ?? []).ToHashSet();
            DateOnly? windowStart = null;
            DateOnly? lastRequired = null;
            for (var dayNumber = from.DayNumber; dayNumber <= targetDate.DayNumber; dayNumber++)
            {
                var day = DateOnly.FromDayNumber(dayNumber);
                var requiresFetch = known is null || !known.Contains(day) || missing.Contains(day);
                if (requiresFetch)
                {
                    windowStart ??= day;
                    lastRequired = day;
                }
                else if (sessions!.Contains(day) && windowStart is { } beginning)
                {
                    windows.Add((asset, beginning, lastRequired!.Value));
                    windowStart = null;
                    lastRequired = null;
                }
            }
            if (windowStart is { } finalStart)
            {
                windows.Add((asset, finalStart, lastRequired!.Value));
            }
        }
        return windows.GroupBy(item => (item.From, item.To)).SelectMany(group =>
        {
            var members = group.Select(item => item.Asset).ToArray();
            return catalog is null ? new[] { new MarketHistoryRequest(members, group.Key.From, group.Key.To) }
                : CatalogMarketHistoryRequests.Create(catalog, members, provider.Name, group.Key.From, group.Key.To);
        }).ToArray();
    }

    private static DateOnly? FirstUnsearched(DateOnly from, DateOnly to, MarketHistoryProbe[] probes)
    {
        foreach (var probe in probes.OrderBy(probe => probe.From))
        {
            if (from > to)
            {
                return null;
            }
            if (probe.From <= from && probe.To >= from)
            {
                if (probe.To >= to)
                {
                    return null;
                }
                from = probe.To.AddDays(1);
            }
        }
        return from <= to ? from : null;
    }

    private async Task RecordEmptyPrefixesAsync(MarketHistoryRequest request, string provider, List<MarketBarInput> bars,
        CancellationToken cancellationToken)
    {
        if (probeStore is null)
        {
            return;
        }
        var boundaries = await marketRepository.GetCoverageAsync(request.Assets.Select(asset => asset.Id).ToArray(), cancellationToken);
        foreach (var asset in request.Assets)
        {
            var first = bars.Where(bar => string.Equals(bar.Symbol, asset.Id, StringComparison.OrdinalIgnoreCase))
                .Select(bar => (DateOnly?)DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime)).Min();
            if (boundaries.TryGetValue(asset.Id, out var boundary) && boundary.FirstDate is { } stored
                && (first is null || stored < first))
            {
                first = stored;
            }
            var to = first is { } observed ? observed.AddDays(-1) : request.To;
            if (to > request.To)
            {
                to = request.To;
            }
            if (to >= request.From)
            {
                // Negative search evidence expires; it is never an instrument inception assertion.
                var now = _clock.GetUtcNow();
                await probeStore.SaveAsync(new(ProbeKey(asset, provider), request.From, to, now, now.AddDays(1)), cancellationToken);
            }
        }
    }

    private string ProbeKey(MarketDataAsset asset, string provider) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Provider = provider,
            asset.Id,
            ProviderSymbol = catalog is null ? asset.ProviderSymbols.GetValueOrDefault(provider) : null,
            Instrument = catalog is null ? asset.Instrument : null,
            EffectiveProviderMappings = catalog is null ? asset.EffectiveProviderMappings : null,
            CatalogId = catalog?.Id
        })));

    public async Task<MarketBarWriteResult> UpsertBarsAsync(IReadOnlyList<MarketBarInput> bars, CancellationToken cancellationToken)
    {
        if (!await _syncGate.WaitAsync(0, cancellationToken))
        {
            throw new AlgoTrader.Application.OperationInProgressException("A market history synchronization or cleanup is already running.");
        }

        try
        {
            var result = await marketRepository.UpsertWithResultAsync(bars, cancellationToken);
            // Separate stores cannot share a transaction. A projection failure remains
            // an explicit failed request; exact replay repairs it without new revisions.
            await historicalStore.UpsertBarsAsync(bars.Select(bar => new HistoricalBar(
                bar.Symbol.ToUpperInvariant(),
                bar.TimestampUtc.ToUniversalTime(),
                bar.Close,
                bar.Provider)), cancellationToken);
            return result;
        }
        finally
        {
            _syncGate.Release();
        }
    }

    public async Task<MarketHistoryClearResult> ClearAsync(CancellationToken cancellationToken)
    {
        if (!await _syncGate.WaitAsync(0, cancellationToken))
        {
            throw new AlgoTrader.Application.OperationInProgressException("A market history synchronization or cleanup is already running.");
        }

        try
        {
            if (probeStore is not null)
            {
                await probeStore.ClearAsync(cancellationToken);
            }
            var marketBarsDeleted = await marketRepository.DeleteAllAsync(cancellationToken);
            var historicalBarsDeleted = await historicalStore.DeleteAllBarsAsync(cancellationToken);
            var result = new MarketHistoryClearResult(marketBarsDeleted, historicalBarsDeleted);
            logger.LogInformation(
                "Market history cleanup {OperationId} deleted {MarketRows} canonical rows and {HistoricalRows} historical rows; native market revisions and probe state are included in the declared retention impact",
                result.OperationId,
                marketBarsDeleted,
                historicalBarsDeleted);
            return result;
        }
        finally
        {
            _syncGate.Release();
        }
    }

    private async Task PersistMissingAsync(
        IReadOnlyList<MarketBarInput> bars,
        Action<int> recordMarketRows,
        Action<int> recordHistoricalRows,
        CancellationToken cancellationToken)
    {

        foreach (var batch in bars.Chunk(2_000))
        {
            var dailyBars = batch
                .Select(NormalizeDailyBarTimestamp)
                .ToArray();
            recordMarketRows(await marketRepository.InsertMissingAsync(dailyBars, cancellationToken));
            recordHistoricalRows(await historicalStore.InsertMissingBarsAsync(
                dailyBars.Select(ToHistoricalBar),
                cancellationToken));
        }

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


