using AlgoTrader.Domain;
using AlgoTrader.MarketData;

namespace AlgoTrader.HostV6;

public static class StoredMarketRevisionSelector
{
    public const string PolicyVersion = "configured-provider-order-latest-known-reconciled-v2";

    public static NativeMarketObservation[] Select(NativeMarketObservation[] revisions, MarketDataAsset asset,
        DateTimeOffset cutoff, DateTimeOffset knownBy)
    {
        if (revisions.Any(row => !string.Equals(row.Symbol, asset.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("Market revision belongs to a different research asset.");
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
                MarketPriceReconciliation.ValidatePrices(latest, asset);
                return latest[0];
            })
            .OrderBy(row => row.AvailableAtUtc).ToArray();
        if (selected.Select(row => (row.BarSize, row.Adjustment)).Distinct().Count() > 1)
        {
            throw new InvalidDataException("Market revisions have incompatible bar-size or adjustment profiles.");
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
