using System.Globalization;
using System.Text.Json;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.MarketData;

public sealed class AlphaVantageWeeklyProvider(HttpClient http, string apiKey) : IWeeklyMarketDataProvider
{
    private const string WeeklySeriesProperty = "Weekly Time Series";
    private const string AdjustedWeeklySeriesProperty = "Weekly Adjusted Time Series";

    public string Name => "AlphaVantage";

    public async Task<IReadOnlyList<MarketBarInput>> GetWeeklyBarsAsync(
        MarketDataAsset asset,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException(
                "Alpha Vantage API key is not configured. Set ALPHAVANTAGE_API_KEY.");
        }

        var symbol = TwelveDataMarketHistoryProvider.GetProviderSymbol(asset, Name);
        var query = $"function=TIME_SERIES_WEEKLY"
            + $"&symbol={Uri.EscapeDataString(symbol)}"
            + $"&apikey={Uri.EscapeDataString(apiKey)}";
        using var response = await http.GetAsync(
            $"https://www.alphavantage.co/query?{query}",
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            body,
            cancellationToken: cancellationToken);
        return ParseResponse(document.RootElement, asset.Id);
    }

    public static IReadOnlyList<MarketBarInput> ParseResponse(JsonElement root, string assetId)
    {
        ProviderResponseParser.ThrowIfProviderError(root, "Alpha Vantage");

        var adjusted = root.TryGetProperty(AdjustedWeeklySeriesProperty, out var series);
        if ((!adjusted && !root.TryGetProperty(WeeklySeriesProperty, out series))
            || series.ValueKind != JsonValueKind.Object)
        {
            throw new MarketDataProviderException(
                "Alpha Vantage response did not contain the weekly time series.");
        }

        var bars = new List<MarketBarInput>();
        foreach (var point in series.EnumerateObject())
        {
            if (!DateOnly.TryParseExact(
                    point.Name,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var sessionDate)
                || !ProviderResponseParser.TryReadDouble(point.Value, "1. open", out var open)
                || !ProviderResponseParser.TryReadDouble(point.Value, "2. high", out var high)
                || !ProviderResponseParser.TryReadDouble(point.Value, "3. low", out var low)
                || !ProviderResponseParser.TryReadDouble(point.Value, "4. close", out var close)
                || !ProviderResponseParser.TryReadDouble(point.Value, adjusted ? "6. volume" : "5. volume", out var volume)
                || !ProviderResponseParser.IsValidBar(open, high, low, close, volume))
            {
                continue;
            }

            double? adjustedClose = null;
            if (adjusted)
            {
                if (!ProviderResponseParser.TryReadDouble(point.Value, "5. adjusted close", out var value) || value <= 0)
                {
                    continue;
                }
                adjustedClose = value;
            }

            var timestamp = new DateTimeOffset(
                sessionDate.ToDateTime(new TimeOnly(23, 0)),
                TimeSpan.Zero);
            bars.Add(new MarketBarInput(assetId, timestamp, open, high, low, close, volume,
                AdjustedClose: adjustedClose, AdjustedCloseBasis: adjusted ? "SplitAndDividendAdjusted" : null));
        }

        if (bars.Count == 0)
        {
            throw new MarketDataProviderException(
                "Alpha Vantage returned no usable weekly bars.");
        }

        return bars.OrderBy(bar => bar.TimestampUtc).ToArray();
    }
}
