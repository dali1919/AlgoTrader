using AlgoTrader.Domain;
using AlgoTrader.MarketData;

namespace AlgoTrader.HostV6;

internal static class MarketPriceReconciliation
{
    public static void ValidatePolicy(MarketDataAsset asset)
    {
        if (asset.PriceReconciliation is not { } policy)
        {
            return;
        }
        if (!double.IsFinite(policy.AbsoluteTolerance) || policy.AbsoluteTolerance < 0
            || !double.IsFinite(policy.RelativeTolerance) || policy.RelativeTolerance < 0
            || asset.Instrument is null || !string.Equals(asset.Currency, asset.Instrument.Currency, StringComparison.Ordinal))
        {
            throw new ArgumentException("Reconciliation requires finite nonnegative tolerances and a consistent stable instrument/currency.");
        }
    }

    public static void ValidatePrices(NativeMarketObservation[] latest, MarketDataAsset asset, DateTimeOffset cutoff, DateTimeOffset knownBy)
    {
        if (asset.PriceReconciliation is not { } policy)
        {
            return;
        }
        var reference = latest[0];
        foreach (var row in latest)
        {
            if (!string.Equals(row.InstrumentId, asset.Instrument?.Id, StringComparison.OrdinalIgnoreCase)
                || !asset.ProviderSymbols.Keys.Contains(row.Provider, StringComparer.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(row.CatalogVersionId)
                || row.CatalogVersionId != reference.CatalogVersionId || row.BarSize != reference.BarSize
                || row.Adjustment != reference.Adjustment || !double.IsFinite(row.Close) || row.Close <= 0)
            {
                throw new InvalidDataException("Provider reconciliation requires comparable instrument, catalog, bar-size and adjustment evidence with finite positive prices.");
            }
            Compare(reference.Close, row.Close, reference.Provider, row.Provider, policy);
            if (policy.CompareAdjustedClose)
            {
                var vintage = row.AdjustmentVintage;
                if (vintage is null || !vintage.IsValid() || vintage.PublishedAtUtc > cutoff
                    || vintage.CapturedAtUtc > knownBy || vintage.CapturedAtUtc > row.RecordedAtUtc)
                {
                    throw new InvalidDataException("Adjusted reconciliation requires an eligible published and captured factor vintage.");
                }
                if (reference.AdjustedClose is not { } expected || row.AdjustedClose is not { } actual
                    || !double.IsFinite(expected) || expected <= 0 || !double.IsFinite(actual) || actual <= 0
                    || reference.AdjustedCloseBasis is not ("SplitAdjusted" or "SplitAndDividendAdjusted")
                    || row.AdjustedCloseBasis != reference.AdjustedCloseBasis)
                {
                    throw new InvalidDataException("Adjusted reconciliation requires finite positive quotes with the same explicit convention.");
                }
                Compare(expected, actual, reference.Provider, row.Provider, policy);
            }
        }
    }

    private static void Compare(double expected, double actual, string referenceProvider, string provider,
        MarketPriceReconciliationPolicy policy)
    {
        var allowance = policy.AbsoluteTolerance + policy.RelativeTolerance * Math.Abs(expected);
        if (!double.IsFinite(allowance) || Math.Abs(actual - expected) > allowance)
        {
            throw new InvalidDataException($"Provider price discrepancy between {referenceProvider} and {provider} exceeds the declared tolerance.");
        }
    }
}
