using AlgoTrader.Domain;
using AlgoTrader.MarketData;

namespace AlgoTrader.HostV6;

public sealed class DataHubAssetOptions
{
    public InstrumentDefinition? Instrument
    {
        get;
        set;
    }
    public bool IsProxy
    {
        get;
        set;
    }
    public string? ProxyRationale
    {
        get;
        set;
    }
    public ProviderInstrumentMapping[]? EffectiveProviderMappings
    {
        get;
        set;
    }
    public DateOnly? CatalogValidFrom
    {
        get;
        set;
    }
    public DateOnly? CatalogValidTo
    {
        get;
        set;
    }

    public string Symbol
    {
        get;
        set;
    } = string.Empty;

    public string Name
    {
        get;
        set;
    } = string.Empty;

    public string Region
    {
        get;
        set;
    } = string.Empty;

    public string Currency
    {
        get;
        set;
    } = string.Empty;

    public string AssetClass
    {
        get;
        set;
    } = string.Empty;

    public string TradingCalendarId
    {
        get;
        set;
    } = "default";

    public DateOnly? HistoryAvailableFrom
    {
        get;
        set;
    }

    public Dictionary<string, string> ProviderSymbols
    {
        get;
        set;
    } = new(StringComparer.OrdinalIgnoreCase);

    public MarketPriceReconciliationPolicy? PriceReconciliation
    {
        get;
        set;
    }

    public MarketDataAsset ToMarketDataAsset()
    {
        return new MarketDataAsset(
            Symbol,
            Name,
            Currency,
            Region,
            AssetClass,
            ProviderSymbols,
            TradingCalendarId,
            HistoryAvailableFrom,
            Instrument,
            IsProxy,
            ProxyRationale,
            EffectiveProviderMappings,
            CatalogValidFrom,
            CatalogValidTo)
        {
            PriceReconciliation = PriceReconciliation
        };
    }
}
