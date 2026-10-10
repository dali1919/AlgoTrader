namespace AlgoTrader.HostV6;

public sealed class DataHubOptions
{
    public bool Enabled
    {
        get;
        set;
    }

    public int IntervalMinutes
    {
        get;
        set;
    } = 1440;

    public int MaxAssets
    {
        get;
        set;
    } = 20;

    public string MarketDataProvider
    {
        get;
        set;
    } = "Stooq";

    public string MacroDataProvider
    {
        get;
        set;
    } = "FredAlfred";

    public DataHubAssetOptions[] Assets
    {
        get;
        set;
    } = [];

    public string[] FredSeries
    {
        get;
        set;
    } = [];

    public string[] NewsQueries
    {
        get;
        set;
    } = [];

    public int MaxNewsPerQuery
    {
        get;
        set;
    } = 25;

    private static DataHubAssetOptions[] CreateDefaultAssets()
    {
        return
        [
            CreateAsset("SPX", "S&P 500", "United States", "USD", "EquityIndex", "^uslc"),
            CreateAsset("NDX", "Nasdaq-100", "United States", "USD", "EquityIndex", "^ndx"),
            CreateAsset("STOXX600", "STOXX Europe 600", "Europe", "EUR", "EquityIndex", "^sxxp"),
            CreateAsset("NIKKEI225", "Nikkei 225", "Japan", "JPY", "EquityIndex", "^nkx"),
            CreateAsset("HSI", "Hang Seng Index", "Hong Kong", "HKD", "EquityIndex", "^hsi"),
            CreateAsset("UST_SHORT", "U.S. Treasury 1-3 Year ETF", "United States", "USD", "BondETF", "shy.us"),
            CreateAsset("UST_LONG", "U.S. Treasury 20+ Year ETF", "United States", "USD", "BondETF", "tlt.us"),
            CreateAsset("GOLD", "Gold ETF", "United States", "USD", "CommodityETF", "gld.us")
        ];
    }

    private static DataHubAssetOptions CreateAsset(
        string symbol,
        string name,
        string region,
        string currency,
        string assetClass,
        string stooqSymbol)
    {
        return new DataHubAssetOptions
        {
            Symbol = symbol,
            Name = name,
            Region = region,
            Currency = currency,
            AssetClass = assetClass,
            ProviderSymbols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Stooq"] = stooqSymbol
            }
        };
    }

    public void ApplyDefaults()
    {
        if (Assets.Length == 0)
        {
            Assets = CreateDefaultAssets();
        }

        if (FredSeries.Length == 0)
        {
            FredSeries = ["FEDFUNDS", "CPIAUCSL", "UNRATE"];
        }

        if (NewsQueries.Length == 0)
        {
            NewsQueries = ["central bank", "geopolitical conflict"];
        }
    }

    public void Validate()
    {
        ApplyDefaults();

        if (MaxAssets is < 1 or > 500 ||
            Assets.Length is < 1 ||
            Assets.Length > MaxAssets ||
            Assets.Select(asset => asset.Symbol).Distinct(StringComparer.OrdinalIgnoreCase).Count() != Assets.Length)
        {
            throw new InvalidOperationException("Invalid asset universe or MaxAssets");
        }

        if (string.IsNullOrWhiteSpace(MarketDataProvider) || string.IsNullOrWhiteSpace(MacroDataProvider))
        {
            throw new InvalidOperationException("MarketDataProvider and MacroDataProvider must be configured");
        }

        foreach (var asset in Assets)
        {
            if (string.IsNullOrWhiteSpace(asset.Symbol) ||
                string.IsNullOrWhiteSpace(asset.Name) ||
                string.IsNullOrWhiteSpace(asset.Currency) ||
                string.IsNullOrWhiteSpace(asset.AssetClass) ||
                asset.Currency.Length != 3 ||
                !asset.ProviderSymbols.Any(mapping =>
                    string.Equals(mapping.Key, MarketDataProvider, StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(mapping.Value)))
            {
                throw new InvalidOperationException($"Invalid asset configuration for {asset.Symbol}");
            }
        }

        if (FredSeries.Length > 30 || FredSeries.Any(series =>
                string.IsNullOrWhiteSpace(series) ||
                !System.Text.RegularExpressions.Regex.IsMatch(series, "^[A-Z0-9_]{2,32}$")))
        {
            throw new InvalidOperationException("Invalid FRED series configuration");
        }
    }
}
