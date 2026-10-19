using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.MarketData;

public sealed class AlpacaMarketHistoryProvider(
    HttpClient http,
    string apiKeyId,
    string apiSecretKey,
    ILogger<AlpacaMarketHistoryProvider>? logger = null,
    AlpacaMarketHistoryOptions? options = null) : IMarketHistoryProvider
{
    private const int MaximumSymbolsPerRequest = 20;
    private const int PageSize = 10_000;

    public string Name => "Alpaca";

    public async Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(
        MarketHistoryRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKeyId) || string.IsNullOrWhiteSpace(apiSecretKey))
        {
            throw new InvalidOperationException("Alpaca credentials are not configured. Set ALPACA_API_KEY_ID and ALPACA_API_SECRET_KEY.");
        }

        if (request.Assets.Count is < 1 or > MaximumSymbolsPerRequest || request.To < request.From)
        {
            throw new ArgumentException("Invalid Alpaca history request.", nameof(request));
        }

        var settings = options ?? new AlpacaMarketHistoryOptions();
        if (settings.Feed is not ("iex" or "sip"))
        {
            throw new ArgumentException("Alpaca history feed must be iex or sip.", nameof(options));
        }
        var adjustmentBasis = settings.Adjustment switch
        {
            "raw" => "Raw",
            "split" => "SplitAdjusted",
            "dividend" => "DividendAdjusted",
            "all" => "SplitAndDividendAdjusted",
            _ => throw new ArgumentException("Unsupported Alpaca history adjustment.", nameof(options))
        };

        var providerSymbols = request.Assets.ToDictionary(
            asset => TwelveDataMarketHistoryProvider.GetProviderSymbol(asset, Name),
            asset => asset.Id,
            StringComparer.OrdinalIgnoreCase);
        var output = new List<MarketBarInput>();
        string? pageToken = null;
        do
        {
            var query = new Dictionary<string, string>
            {
                ["symbols"] = string.Join(",", providerSymbols.Keys),
                ["timeframe"] = "1Day",
                ["start"] = request.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00Z",
                ["end"] = request.To.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T00:00:00Z",
                ["limit"] = PageSize.ToString(CultureInfo.InvariantCulture),
                ["adjustment"] = settings.Adjustment,
                ["feed"] = settings.Feed
            };
            if (!string.IsNullOrWhiteSpace(pageToken))
            {
                query["page_token"] = pageToken;
            }

            var uri = BuildUri("https://data.alpaca.markets/v2/stocks/bars", query);
            using var message = new HttpRequestMessage(HttpMethod.Get, uri);
            message.Headers.Add("APCA-API-KEY-ID", apiKeyId);
            message.Headers.Add("APCA-API-SECRET-KEY", apiSecretKey);
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var requestId = GetRequestId(response);
            if (!response.IsSuccessStatusCode)
            {
                logger?.LogWarning(
                    "Alpaca market-data request failed with HTTP {StatusCode}; X-Request-ID {RequestId}",
                    (int)response.StatusCode,
                    requestId ?? "unavailable");
                throw new HttpRequestException(
                    $"Alpaca market-data request failed with HTTP {(int)response.StatusCode} ({response.StatusCode}); X-Request-ID={requestId ?? "unavailable"}.",
                    null,
                    response.StatusCode);
            }

            logger?.LogInformation(
                "Alpaca market-data page received for symbols {Symbols}; X-Request-ID {RequestId}",
                string.Join(",", providerSymbols.Keys),
                requestId ?? "unavailable");
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
            output.AddRange(ParseResponse(document.RootElement, providerSymbols)
                .Select(bar => bar with { Adjustment = adjustmentBasis, CloseConvention = "ConsolidatedDaily" }));
            pageToken = document.RootElement.TryGetProperty("next_page_token", out var token)
                && token.ValueKind == JsonValueKind.String
                    ? token.GetString()
                    : null;
        }
        while (!string.IsNullOrWhiteSpace(pageToken));

        return output.Where(bar => DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime) >= request.From
            && DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime) <= request.To)
            .OrderBy(bar => bar.Symbol).ThenBy(bar => bar.TimestampUtc).ToArray();
    }

    public static IReadOnlyList<MarketBarInput> ParseResponse(
        JsonElement root,
        IReadOnlyDictionary<string, string> assetIdByProviderSymbol)
    {
        if (!root.TryGetProperty("bars", out var symbolBars) || symbolBars.ValueKind != JsonValueKind.Object)
        {
            throw new MarketDataProviderException("Alpaca response did not contain a bars object.");
        }

        var output = new List<MarketBarInput>();
        foreach (var symbol in symbolBars.EnumerateObject())
        {
            if (!assetIdByProviderSymbol.TryGetValue(symbol.Name, out var assetId)
                || symbol.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var bar in symbol.Value.EnumerateArray())
            {
                if (!bar.TryGetProperty("t", out var timestampValue)
                    || timestampValue.ValueKind != JsonValueKind.String
                    || !DateTimeOffset.TryParse(timestampValue.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var timestamp)
                    || !ProviderResponseParser.TryReadDouble(bar, "o", out var open)
                    || !ProviderResponseParser.TryReadDouble(bar, "h", out var high)
                    || !ProviderResponseParser.TryReadDouble(bar, "l", out var low)
                    || !ProviderResponseParser.TryReadDouble(bar, "c", out var close)
                    || !ProviderResponseParser.TryReadDouble(bar, "v", out var volume)
                    || !ProviderResponseParser.IsValidBar(open, high, low, close, volume))
                {
                    continue;
                }

                output.Add(new MarketBarInput(assetId, timestamp.ToUniversalTime(), open, high, low, close, volume));
            }
        }

        return output;
    }

    private static string? GetRequestId(HttpResponseMessage response)
    {
        return response.Headers.TryGetValues("X-Request-ID", out var values)
            ? values.FirstOrDefault()
            : null;
    }

    private static Uri BuildUri(string baseUri, IReadOnlyDictionary<string, string> query)
    {
        var queryString = string.Join('&', query.Select(pair =>
            $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        return new Uri($"{baseUri}?{queryString}");
    }
}
