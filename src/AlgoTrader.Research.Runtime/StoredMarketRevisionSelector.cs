using AlgoTrader.Domain;
using AlgoTrader.MarketData;

namespace AlgoTrader.HostV6;

public static class StoredMarketRevisionSelector
{
    public const string PolicyVersion = "configured-provider-order-latest-known-reconciled-catalog-v5";

    public static NativeMarketObservation[] Select(NativeMarketObservation[] revisions, MarketDataAsset asset,
        DateTimeOffset cutoff, DateTimeOffset knownBy, InstrumentCatalogSnapshot? catalog = null)
    {
        if (revisions.Any(row => !string.Equals(row.Symbol, asset.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("Market revision belongs to a different research asset.");
        }
        if (catalog is not null)
        {
            InstrumentCatalog.Validate(catalog);
        }
        MarketPriceReconciliation.ValidatePolicy(asset);
        var preference = asset.ProviderSymbols.Keys.ToArray();
        var selected = revisions.Where(row => row.AvailableAtUtc <= cutoff && row.RecordedAtUtc <= knownBy)
            .GroupBy(row => row.AvailableAtUtc.UtcTicks)
            .Select(group =>
            {
                var latest = group.GroupBy(row => row.Provider, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(provider => Rank(preference, provider.Key))
                    .Select(LatestUnambiguous).ToArray();
                var datedAsset = asset;
                if (catalog is not null)
                {
                    foreach (var row in latest)
                    {
                        if (catalog.ReferenceSources is not null)
                        {
                            var date = DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime);
                            ReferenceSourceIntegrity.RequireEligible(catalog.ReferenceSources, date, date, row.AvailableAtUtc, knownBy);
                        }
                        ResolvedResearchInstrument resolved;
                        try
                        {
                            resolved = InstrumentCatalog.Resolve(catalog, asset.Id, row.Provider,
                                DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime));
                        }
                        catch (InvalidOperationException error)
                        {
                            throw new InvalidDataException("Market revision is outside the dated universe, mapping or instrument lifetime.", error);
                        }
                        if (row.CatalogVersionId != catalog.Id
                            || !string.Equals(row.InstrumentId, resolved.Instrument.Id, StringComparison.OrdinalIgnoreCase)
                            || !string.Equals(row.SourceProviderSymbol, resolved.ProviderSymbol, StringComparison.Ordinal))
                        {
                            throw new InvalidDataException("Market revision identity disagrees with the dated catalog.");
                        }
                        datedAsset = asset with
                        {
                            Instrument = resolved.Instrument,
                            Currency = resolved.Instrument.Currency
                        };
                    }
                }
                MarketPriceReconciliation.ValidatePrices(latest, datedAsset, cutoff, knownBy);
                return latest[0];
            })
            .OrderBy(row => row.AvailableAtUtc).ToArray();
        if (selected.Length == 0 && asset.PriceReconciliation?.MinimumProviderCount is > 1)
        {
            throw new InvalidDataException("Independent provider quorum requires eligible market observations.");
        }
        if (selected.Select(row => (row.BarSize, row.Adjustment)).Distinct().Count() > 1)
        {
            throw new InvalidDataException("Market revisions have incompatible bar-size or adjustment profiles.");
        }
        if (catalog is not null && selected.Select(row => catalog.Instruments.Single(instrument =>
                string.Equals(instrument.Id, row.InstrumentId, StringComparison.OrdinalIgnoreCase)))
            .Select(instrument => (instrument.Currency, instrument.TradingCalendarId)).Distinct().Count() > 1)
        {
            throw new InvalidDataException("Historical market series changes currency/calendar; explicit conversion or roll policy is required.");
        }
        return selected;
    }

    private static NativeMarketObservation LatestUnambiguous(IEnumerable<NativeMarketObservation> revisions)
    {
        var rows = revisions.ToArray();
        var latestCapture = rows.Max(row => row.RecordedAtUtc);
        var tied = rows.Where(row => row.RecordedAtUtc == latestCapture).OrderBy(row => row.VersionId, StringComparer.Ordinal).ToArray();
        var first = tied[0];
        // Version IDs may differ on an exact replay; conflicting same-instant evidence has no defensible chronology.
        if (tied.Any(row => (row with { VersionId = first.VersionId }) != first))
        {
            throw new InvalidDataException("Conflicting market revisions have the same provider and capture instant.");
        }
        return first;
    }

    private static int Rank(string[] preference, string provider)
    {
        var rank = Array.FindIndex(preference, candidate => string.Equals(candidate, provider, StringComparison.OrdinalIgnoreCase));
        return rank < 0 ? int.MaxValue : rank;
    }
}
