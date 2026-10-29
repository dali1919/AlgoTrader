using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.MarketData;
using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;

namespace AlgoTrader.HostV6;

public sealed class NativeTechnicalInputReader(IMarketObservationReader observations, ITradingCalendarStore calendars,
    IReadOnlyList<MarketDataAsset> assets, InstrumentCatalogSnapshot catalog, TimeProvider clock)
{
    public async Task<NativeTechnicalInput> ReadAsync(string symbol, DateTimeOffset from, DateTimeOffset decisionAt,
        string temporalMode, CancellationToken cancellationToken, DateTimeOffset? observedThrough = null)
    {
        var now = clock.GetUtcNow();
        if (string.IsNullOrWhiteSpace(symbol) || from.Offset != TimeSpan.Zero || decisionAt.Offset != TimeSpan.Zero
            || from >= decisionAt || decisionAt > now || decisionAt - from > TimeSpan.FromDays(5500)
            || temporalMode is not ("StrictObservedAsOf" or "HistoricalReconstruction"))
        {
            throw new ArgumentException("A bounded UTC native window, nonfuture decision and explicit temporal mode are required.");
        }
        var asset = assets.SingleOrDefault(value => value.Id == symbol)
            ?? throw new ArgumentException("The symbol is absent from the configured native catalog.");
        var knownThrough = temporalMode == "StrictObservedAsOf" ? decisionAt : observedThrough ?? now;
        if (knownThrough > now || knownThrough < decisionAt)
        {
            throw new ArgumentException("Native source observation cutoff must lie between the market decision and the current clock.");
        }
        var revisions = await observations.ReadObservationsAsync(symbol, from, decisionAt, temporalMode, cancellationToken);
        if (revisions.Any(row => !asset.ProviderSymbols.Keys.Contains(row.Provider, StringComparer.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("Native observations contain a provider outside the declared selection policy.");
        }
        var selected = StoredMarketRevisionSelector.Select(revisions, asset, decisionAt, knownThrough, catalog);
        if (selected.Length is < 220 or > 5500 || selected.Any(row => row.Adjustment != "SplitAdjusted" || row.BarSize != "1d"
            || row.CloseConvention is not ("ExchangeEndOfDay" or "ConsolidatedDaily" or "PrimaryExchangeAuction"))
            || selected.Select(row => row.CloseConvention).Distinct(StringComparer.Ordinal).Count() != 1)
        {
            throw new InvalidDataException("At least 220 native daily split-adjusted OHLC observations with explicit close convention are required.");
        }
        var first = DateOnly.FromDateTime(from.UtcDateTime);
        var last = DateOnly.FromDateTime(decisionAt.UtcDateTime);
        var snapshots = await calendars.GetIntersectingAsync(asset.TradingCalendarId, first, last, cancellationToken);
        var days = new Dictionary<DateOnly, CalendarDay>();
        var used = new List<TradingCalendarSnapshot>();
        foreach (var snapshot in snapshots)
        {
            TradingCalendarIntegrity.Validate(snapshot);
            if (snapshot.CalendarId != asset.TradingCalendarId)
            {
                throw new InvalidDataException("The stored calendar belongs to another market.");
            }
            var applicable = snapshot.Days.Where(day => day.Date >= first && day.Date <= last && !days.ContainsKey(day.Date)).ToArray();
            if (applicable.Length == 0)
            {
                continue;
            }
            // Reconstruction admits references observed by its frozen cutoff; strict inference binds publication to the decision.
            if (temporalMode == "StrictObservedAsOf" || snapshot.ReferenceSources is not null)
            {
                ReferenceSourceIntegrity.RequireEligible(snapshot.ReferenceSources, applicable.Min(day => day.Date),
                    applicable.Max(day => day.Date), temporalMode == "StrictObservedAsOf" ? decisionAt : knownThrough, knownThrough);
            }
            used.Add(snapshot);
            foreach (var day in applicable)
            {
                days.Add(day.Date, day);
            }
        }
        if (days.Count != last.DayNumber - first.DayNumber + 1)
        {
            throw new InvalidDataException("The reference calendar does not cover every day in the requested native window.");
        }
        var expected = days.Values.Where(day => day.CloseUtc is not null && day.CloseUtc <= decisionAt)
            .Select(day => day.Date).Order().ToArray();
        var actual = selected.Select(row => DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime)).ToArray();
        if (!expected.SequenceEqual(actual) || selected.Any(row => row.AvailableAtUtc < days[DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime)].CloseUtc))
        {
            throw new InvalidDataException("Native sessions are missing, unexpected or available before the reference market close.");
        }
        var series = new TechnicalMlSeries(symbol, "SplitAdjustedOHLCNoDividends", selected.Select(row =>
            new TechnicalMlBar(DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime), row.AvailableAtUtc,
                row.Open, row.High, row.Low, row.Close, row.Volume, VolumeQualified: false)).ToArray(), asset.Currency);
        TechnicalFeatureBuilder.Build(series);
        var input = new NativeTechnicalInput(series, selected, selected[0].CloseConvention!, catalog.Id, MlContentIdentity.Compute(used),
            used.Select(snapshot => snapshot.Id).ToArray(), StoredMarketRevisionSelector.PolicyVersion,
            temporalMode, decisionAt, knownThrough, string.Empty);
        return input with
        {
            Sha256 = MlContentIdentity.Compute(input)
        };
    }
}
