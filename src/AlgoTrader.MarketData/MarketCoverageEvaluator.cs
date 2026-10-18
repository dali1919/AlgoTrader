using AlgoTrader.Infrastructure;
using AlgoTrader.Domain;

namespace AlgoTrader.MarketData;

public static class MarketCoverageEvaluator
{
    private const int MaximumInitialHistoryDelayDays = 7;

    public static MarketAssetCoverage[] Evaluate(
        IReadOnlyList<MarketDataAsset> assets,
        IReadOnlyDictionary<string, HashSet<DateOnly>> sessionDates,
        IReadOnlyDictionary<string, MarketBarCoverage> boundaries,
        DateOnly requestedFrom,
        DateOnly requestedTo,
        IReadOnlyDictionary<string, HashSet<DateOnly>>? referenceCalendars = null,
        IReadOnlyDictionary<string, HashSet<DateOnly>>? referenceDates = null,
        InstrumentCatalogSnapshot? catalog = null)
    {
        if (requestedTo < requestedFrom)
        {
            throw new ArgumentException("The market coverage window is invalid.");
        }

        if (catalog is not null)
        {
            InstrumentCatalog.Validate(catalog);
        }
        return assets
            .GroupBy(asset => asset.TradingCalendarId, StringComparer.OrdinalIgnoreCase)
            .SelectMany(calendarGroup => EvaluateCalendarGroup(
                calendarGroup.ToArray(),
                sessionDates,
                boundaries,
                requestedFrom,
                requestedTo,
                referenceCalendars,
                referenceDates, catalog))
            .OrderBy(coverage => coverage.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IEnumerable<MarketAssetCoverage> EvaluateCalendarGroup(
        MarketDataAsset[] assets,
        IReadOnlyDictionary<string, HashSet<DateOnly>> sessionDates,
        IReadOnlyDictionary<string, MarketBarCoverage> boundaries,
        DateOnly requestedFrom,
        DateOnly requestedTo,
        IReadOnlyDictionary<string, HashSet<DateOnly>>? referenceCalendars,
        IReadOnlyDictionary<string, HashSet<DateOnly>>? referenceDates, InstrumentCatalogSnapshot? catalog)
    {
        var declaredReference = referenceCalendars?.FirstOrDefault(entry =>
            string.Equals(entry.Key, assets[0].TradingCalendarId, StringComparison.OrdinalIgnoreCase)).Value;
        var hasReferenceCalendar = declaredReference is not null;
        var knownDates = referenceDates?.FirstOrDefault(entry =>
            string.Equals(entry.Key, assets[0].TradingCalendarId, StringComparison.OrdinalIgnoreCase)).Value;
        var referenceSessions = (declaredReference ?? assets
            .SelectMany(asset => sessionDates.TryGetValue(asset.Id, out var dates)
                ? dates
                : Enumerable.Empty<DateOnly>()).ToHashSet())
            .Where(date => date >= requestedFrom && date <= requestedTo)
            .Distinct()
            .Order()
            .ToArray();

        foreach (var asset in assets)
        {
            var expectedFrom = asset.HistoryAvailableFrom ?? requestedFrom;
            if (expectedFrom < requestedFrom)
            {
                expectedFrom = requestedFrom;
            }

            var expectedSessions = referenceSessions
                .Where(date => date >= expectedFrom && (catalog is null || IsEligibleMember(catalog, asset.Id, date)))
                .ToArray();
            var observedSessions = sessionDates.TryGetValue(asset.Id, out var observedDates)
                ? observedDates.Where(date => date >= expectedFrom && date <= requestedTo).ToHashSet()
                : new HashSet<DateOnly>();
            var missingSessions = expectedSessions
                .Where(date => !observedSessions.Contains(date))
                .ToArray();
            var unexpectedSessions = hasReferenceCalendar
                ? observedSessions.Where(date => knownDates is null || knownDates.Contains(date)).Except(expectedSessions).Order().ToArray()
                : Array.Empty<DateOnly>();
            boundaries.TryGetValue(asset.Id, out var boundary);
            var warnings = new List<string>();
            var calendarComplete = hasReferenceCalendar && (knownDates is null ||
                knownDates.Count(date => date >= expectedFrom && date <= requestedTo) == requestedTo.DayNumber - expectedFrom.DayNumber + 1);
            if (hasReferenceCalendar && !calendarComplete)
            {
                warnings.Add("Reference calendar covers only part of the requested range; dates outside its declared windows remain unverified.");
            }

            if (!hasReferenceCalendar && assets.Length == 1)
            {
                warnings.Add("No peer symbol shares this calendar; internal missing sessions cannot be verified.");
            }
            else if (!hasReferenceCalendar)
            {
                warnings.Add("Peer observations do not establish an independent exchange session calendar.");
            }

            if (expectedSessions.Length == 0 && !hasReferenceCalendar)
            {
                warnings.Add("No observed calendar sessions are available in the requested range.");
            }

            if (boundary?.FirstDate is null && (!hasReferenceCalendar || expectedSessions.Length > 0))
            {
                warnings.Add("No market bars are stored for this symbol.");
            }
            else if (!hasReferenceCalendar && expectedSessions.Length > 0 &&
                expectedSessions[0].DayNumber - expectedFrom.DayNumber > MaximumInitialHistoryDelayDays)
            {
                warnings.Add("Stored history begins more than seven calendar days after the requested start.");
            }

            if (missingSessions.Length > 0)
            {
                warnings.Add(hasReferenceCalendar
                    ? $"Missing {missingSessions.Length} reference-calendar sessions."
                    : $"Missing {missingSessions.Length} peer-calendar sessions.");
            }
            if (unexpectedSessions.Length > 0)
            {
                warnings.Add($"Observed {unexpectedSessions.Length} bars outside the declared reference sessions.");
            }

            var observedCount = expectedSessions.Length == 0
                ? observedSessions.Count
                : expectedSessions.Length - missingSessions.Length;
            var coverageRatio = expectedSessions.Length == 0
                ? hasReferenceCalendar ? 1 : 0
                : (double)observedCount / expectedSessions.Length;
            var startIsCovered = hasReferenceCalendar || boundary?.FirstDate is not null &&
                (expectedSessions.Length == 0 ||
                    expectedSessions[0].DayNumber - expectedFrom.DayNumber <= MaximumInitialHistoryDelayDays);
            var isComplete = calendarComplete &&
                startIsCovered &&
                (boundary?.LastDate is not null || expectedSessions.Length == 0) &&
                missingSessions.Length == 0 && unexpectedSessions.Length == 0;

            yield return new MarketAssetCoverage(
                asset.Id,
                asset.TradingCalendarId,
                expectedFrom,
                requestedTo,
                boundary?.FirstDate,
                boundary?.LastDate,
                expectedSessions.Length,
                observedCount,
                coverageRatio,
                missingSessions,
                hasReferenceCalendar,
                isComplete,
                warnings.ToArray(),
                unexpectedSessions,
                ReferenceCalendarComplete: calendarComplete);
        }
    }
    private static bool IsEligibleMember(InstrumentCatalogSnapshot catalog, string assetId, DateOnly date)
    {
        var binding = catalog.Bindings.SingleOrDefault(item => string.Equals(item.ResearchAssetId, assetId, StringComparison.OrdinalIgnoreCase)
            && InstrumentCatalog.Includes(item.ValidFrom, item.ValidTo, date));
        return binding is not null && catalog.Memberships.Any(item => string.Equals(item.UniverseId, "default", StringComparison.OrdinalIgnoreCase)
            && string.Equals(item.ResearchAssetId, assetId, StringComparison.OrdinalIgnoreCase)
            && InstrumentCatalog.Includes(item.ValidFrom, item.ValidTo, date))
            && InstrumentCatalog.IsTradable(catalog.Instruments.Single(item => string.Equals(item.Id, binding.InstrumentId, StringComparison.OrdinalIgnoreCase)), date);
    }

}
