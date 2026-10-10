using System.Globalization;
using System.Text.Json;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.MarketData;

public sealed class AlphaVantageIntradayProvider(HttpClient http, string apiKey) : IIntradayMarketDataProvider
{
    public string Name => "AlphaVantage";

    public async Task<IReadOnlyList<MarketBarInput>> GetLatestIntradayBarsAsync(
        MarketDataAsset asset,
        string interval,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Alpha Vantage API key is not configured. Set ALPHAVANTAGE_API_KEY.");
        }

        if (interval is not ("1min" or "5min"))
        {
            throw new ArgumentException("Alpha Vantage interval must be 1min or 5min.", nameof(interval));
        }

        var symbol = TwelveDataMarketHistoryProvider.GetProviderSymbol(asset, Name);
        var query = new Dictionary<string, string>
        {
            ["function"] = "TIME_SERIES_INTRADAY",
            ["symbol"] = symbol,
            ["interval"] = interval,
            ["outputsize"] = "compact",
            ["extended_hours"] = "false",
            ["apikey"] = apiKey
        };
        var queryString = string.Join('&', query.Select(pair =>
            $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        using var response = await http.GetAsync(
            $"https://www.alphavantage.co/query?{queryString}",
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        return ParseResponse(document.RootElement, asset.Id, interval);
    }

    public static IReadOnlyList<MarketBarInput> ParseResponse(JsonElement root, string assetId, string interval)
    {
        ProviderResponseParser.ThrowIfProviderError(root, "Alpha Vantage");
        var seriesKey = $"Time Series ({interval})";
        if (!root.TryGetProperty(seriesKey, out var series) || series.ValueKind != JsonValueKind.Object)
        {
            throw new MarketDataProviderException("Alpha Vantage response did not contain the requested intraday series. Check API entitlement and symbol access.");
        }

        var bars = new List<MarketBarInput>();
        foreach (var point in series.EnumerateObject())
        {
            if (!DateTimeOffset.TryParse(point.Name, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp)
                || !ProviderResponseParser.TryReadDouble(point.Value, "1. open", out var open)
                || !ProviderResponseParser.TryReadDouble(point.Value, "2. high", out var high)
                || !ProviderResponseParser.TryReadDouble(point.Value, "3. low", out var low)
                || !ProviderResponseParser.TryReadDouble(point.Value, "4. close", out var close)
                || !ProviderResponseParser.TryReadDouble(point.Value, "5. volume", out var volume)
                || !ProviderResponseParser.IsValidBar(open, high, low, close, volume))
            {
                continue;
            }

            bars.Add(new MarketBarInput(assetId, timestamp.ToUniversalTime(), open, high, low, close, volume));
        }

        if (bars.Count == 0)
        {
            throw new MarketDataProviderException("Alpha Vantage returned no usable intraday bars.");
        }

        return bars.OrderBy(bar => bar.TimestampUtc).ToArray();
    }
}
