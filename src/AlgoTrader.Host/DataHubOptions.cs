using AlgoTrader.Domain;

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

    public DateOnly InitialHistoryStart { get; set; } = new(2015, 1, 1);

    public string MarketDataProvider
    {
        get;
        set;
    } = "TwelveData";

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

    public string[] FedRssFeeds
    {
        get;
        set;
    } = [];

    public int MaxFedRssItemsPerFeed
    {
        get;
        set;
    } = 25;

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
            CreateAsset("SPX", "S&P 500 ETF proxy", "United States", "USD", "EquityETFProxy", "SPY"),
            CreateAsset("NDX", "Nasdaq-100 ETF proxy", "United States", "USD", "EquityETFProxy", "QQQ"),
            CreateAsset("STOXX600", "STOXX Europe 600 ETF proxy", "Europe", "USD", "EquityETFProxy", "VGK"),
            CreateAsset("NIKKEI225", "Nikkei 225 ETF proxy", "Japan", "USD", "EquityETFProxy", "EWJ"),
            CreateAsset("HSI", "Hang Seng ETF proxy", "Hong Kong", "USD", "EquityETFProxy", "EWH"),
            CreateAsset("UST_SHORT", "U.S. Treasury 1-3 Year ETF", "United States", "USD", "BondETF", "SHY"),
            CreateAsset("UST_LONG", "U.S. Treasury 20+ Year ETF", "United States", "USD", "BondETF", "TLT"),
            CreateAsset("GOLD", "Gold ETF", "United States", "USD", "CommodityETF", "GLD")
        ];
    }

    private static DataHubAssetOptions CreateAsset(
        string symbol,
        string name,
        string region,
        string currency,
        string assetClass,
        string alphaVantageSymbol)
    {
        return new DataHubAssetOptions
        {
            Symbol = symbol,
            Name = name,
            Region = region,
            Currency = currency,
            AssetClass = assetClass,
            TradingCalendarId = "US_ETF",
            Instrument = new InstrumentDefinition("US-ETF-" + alphaVantageSymbol, alphaVantageSymbol,
                alphaVantageSymbol + " observation instrument", currency, "US_LISTED", "America/New_York", "ETF", "US_ETF"),
            IsProxy = true,
            ProxyRationale = "Configured ETF approximation; exact benchmark equivalence is not asserted.",
            ProviderSymbols = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["TwelveData"] = alphaVantageSymbol,
                ["Alpaca"] = alphaVantageSymbol,
                ["AlphaVantage"] = alphaVantageSymbol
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

        if (FedRssFeeds.Length == 0)
        {
            FedRssFeeds =
            [
                "https://www.federalreserve.gov/feeds/press_monetary.xml",
                "https://www.federalreserve.gov/feeds/speeches.xml"
            ];
        }

        if (NewsQueries.Length == 0)
        {
            NewsQueries = ["central bank", "geopolitical conflict"];
        }
    }

    private static bool IsAllowedFedRssFeed(string value)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && string.Equals(uri.Host, "www.federalreserve.gov", StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.StartsWith("/feeds/", StringComparison.OrdinalIgnoreCase)
            && uri.AbsolutePath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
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

        if (FedRssFeeds.Length is < 1 or > 10
            || MaxFedRssItemsPerFeed is < 1 or > 100
            || FedRssFeeds.Any(feed => !IsAllowedFedRssFeed(feed)))
        {
            throw new InvalidOperationException("Invalid Federal Reserve RSS feed configuration");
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

        _ = AlgoTrader.MarketData.InstrumentCatalogFactory.Create(
            Assets.Select(asset => asset.ToMarketDataAsset()).ToArray(), InitialHistoryStart);

        if (FredSeries.Length > 30 || FredSeries.Any(series =>
                string.IsNullOrWhiteSpace(series) ||
                !System.Text.RegularExpressions.Regex.IsMatch(series, "^[A-Z0-9_]{2,32}$")))
        {
            throw new InvalidOperationException("Invalid FRED series configuration");
        }
    }
}
