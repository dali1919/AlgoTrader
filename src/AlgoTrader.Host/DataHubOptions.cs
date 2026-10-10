namespace AlgoTrader.HostV6;

public sealed class DataHubOptions
{
    public bool Enabled { get; set; }

    public int IntervalMinutes { get; set; } = 1440;

    public int MaxAssets { get; set; } = 20;

    public string MarketDataProvider { get; set; } = "Stooq";

    public string MacroDataProvider { get; set; } = "FredAlfred";

    public DataHubAssetOptions[] Assets { get; set; } = [];

    public string[] FredSeries { get; set; } = ["FEDFUNDS", "CPIAUCSL", "UNRATE"];

    public string[] NewsQueries { get; set; } = ["central bank", "geopolitical conflict"];

    public int MaxNewsPerQuery { get; set; } = 25;

    public void Validate()
    {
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
