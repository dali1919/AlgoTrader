using AlgoTrader.Domain;
using AlgoTrader.MarketData;

namespace AlgoTrader.HostV6;

public static class StoredMarketRevisionSelector
{
    public const string PolicyVersion = "configured-provider-order-then-first-observed/latest-known-v1";

    public static NativeMarketObservation[] Select(NativeMarketObservation[] revisions, MarketDataAsset asset,
        DateTimeOffset cutoff, DateTimeOffset knownBy)
    {
        if (revisions.Any(row => !string.Equals(row.Symbol, asset.Id, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("Market revision belongs to a different research asset.");
        }
        var preference = asset.ProviderSymbols.Keys.ToArray();
        var selected = revisions.Where(row => row.AvailableAtUtc <= cutoff && row.RecordedAtUtc <= knownBy)
            .GroupBy(row => row.AvailableAtUtc.UtcTicks)
            .Select(group => group.GroupBy(row => row.Provider, StringComparer.OrdinalIgnoreCase)
                .OrderBy(provider => Rank(preference, provider.Key))
                .First().OrderBy(row => row.RecordedAtUtc).Last())
            .OrderBy(row => row.AvailableAtUtc).ToArray();
        if (selected.Select(row => (row.BarSize, row.Adjustment)).Distinct().Count() > 1)
        {
            throw new InvalidDataException("Market revisions have incompatible bar-size or adjustment profiles.");
        }
        return selected;
    }

    private static int Rank(string[] preference, string provider)
    {
        var rank = Array.FindIndex(preference, candidate => string.Equals(candidate, provider, StringComparison.OrdinalIgnoreCase));
        return rank < 0 ? int.MaxValue : rank;
    }
}
