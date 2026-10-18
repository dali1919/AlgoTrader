using System.Globalization;
using System.Text.Json;
using AlgoTrader.Infrastructure;
using Microsoft.Extensions.Logging;

namespace AlgoTrader.MarketData;

public sealed class TwelveDataMarketHistoryProvider(HttpClient http, string apiKey, ILogger<TwelveDataMarketHistoryProvider>? logger = null,
    TwelveDataMarketHistoryOptions? options = null) : IMarketHistoryProvider
{
    // The Basic plan allows 8 credits per minute; one daily series consumes one credit.
    private static readonly DateOnly MinimumRequestDate = new(1990, 1, 1);
    private const int MaximumSymbolsPerRequest = 8;
    private const int MaximumAssetsPerSync = 20;
    private static readonly TimeSpan BasicQuotaWindow = TimeSpan.FromMinutes(1);
    private readonly SemaphoreSlim _quotaGate = new(1, 1);
    private readonly Queue<DateTimeOffset> _creditReservations = new();

    public string Name => "TwelveData";
    public DateOnly? EarliestRequestDate => MinimumRequestDate;

    public async Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(
        MarketHistoryRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Twelve Data API key is not configured. Set TWELVEDATA_API_KEY.");
        }

        ValidateRequest(request);
        var settings = options ?? new TwelveDataMarketHistoryOptions();
        var adjustmentBasis = settings.Adjustment switch
        {
            "none" => "Raw",
            "splits" => "SplitAdjusted",
            "dividends" => "DividendAdjusted",
            "all" => "SplitAndDividendAdjusted",
            _ => throw new ArgumentException("Unsupported Twelve Data history adjustment.", nameof(options))
        };
        var results = new List<MarketBarInput>();
        foreach (var chunk in request.Assets.Chunk(MaximumSymbolsPerRequest))
        {
            await WaitForBasicQuotaAsync(chunk.Length, cancellationToken);
            var symbols = chunk.Select(asset => GetProviderSymbol(asset, Name)).ToArray();
            var query = new Dictionary<string, string>
            {
                ["symbol"] = string.Join(",", symbols),
                ["interval"] = "1day",
                ["outputsize"] = "5000",
                ["start_date"] = request.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["end_date"] = request.To.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["adjust"] = settings.Adjustment,
                ["apikey"] = apiKey,
                ["format"] = "JSON"
            };
            var uri = BuildUri("https://api.twelvedata.com/time_series", query);
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var creditsUsed = GetHeader(response, "api-credits-used");
            var creditsLeft = GetHeader(response, "api-credits-left");
            if (!response.IsSuccessStatusCode)
            {
                logger?.LogWarning(
                    "Twelve Data request for {Symbols} failed with HTTP {StatusCode}; credits used {CreditsUsed}, credits left {CreditsLeft}",
                    string.Join(",", symbols),
                    (int)response.StatusCode,
                    creditsUsed ?? "unknown",
                    creditsLeft ?? "unknown");
                throw new HttpRequestException(
                    $"Twelve Data request failed with HTTP {(int)response.StatusCode} ({response.StatusCode}); credits used={creditsUsed ?? "unknown"}, credits left={creditsLeft ?? "unknown"}.",
                    null,
                    response.StatusCode);
            }

            logger?.LogInformation(
                "Twelve Data history batch completed for {Symbols}; credits used {CreditsUsed}, credits left {CreditsLeft}",
                string.Join(",", symbols),
                creditsUsed ?? "unknown",
                creditsLeft ?? "unknown");
            await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
            results.AddRange(ParseResponse(document.RootElement, chunk, DateTimeOffset.UtcNow)
                .Select(bar => bar with { Adjustment = adjustmentBasis, CloseConvention = "ExchangeEndOfDay" }));
        }

        return results.Where(bar => DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime) >= request.From
            && DateOnly.FromDateTime(bar.TimestampUtc.UtcDateTime) <= request.To).ToArray();
    }

    public static IReadOnlyList<MarketBarInput> ParseResponse(
        JsonElement root,
        IReadOnlyList<MarketDataAsset> assets,
        DateTimeOffset availableThroughUtc)
    {
        ProviderResponseParser.ThrowIfProviderError(root, "Twelve Data");
        var byProviderSymbol = assets.ToDictionary(
            asset => GetProviderSymbol(asset, "TwelveData"),
            asset => asset.Id,
            StringComparer.OrdinalIgnoreCase);
        var bars = new List<MarketBarInput>();

        if (root.TryGetProperty("values", out var singleSeries))
        {
            if (assets.Count != 1)
            {
                throw new MarketDataProviderException("Twelve Data returned one series for a multi-symbol request.");
            }

            bars.AddRange(ParseSeries(singleSeries, assets[0].Id, availableThroughUtc));
            return bars;
        }

        foreach (var property in root.EnumerateObject())
        {
            if (!byProviderSymbol.TryGetValue(property.Name, out var assetId)
                || !property.Value.TryGetProperty("values", out var values))
            {
                continue;
            }

            bars.AddRange(ParseSeries(values, assetId, availableThroughUtc));
        }

        if (bars.Count == 0)
        {
            throw new MarketDataProviderException("Twelve Data returned no usable daily bars for the requested symbols.");
        }

        return bars;
    }

    private static IReadOnlyList<MarketBarInput> ParseSeries(
        JsonElement values,
        string assetId,
        DateTimeOffset availableThroughUtc)
    {
        return ProviderResponseParser.ParseDailyValues(
            values,
            assetId,
            availableThroughUtc,
            "open",
            "high",
            "low",
            "close",
            "volume",
            "datetime");
    }

    internal static string GetProviderSymbol(MarketDataAsset asset, string providerName)
    {
        var match = asset.ProviderSymbols.FirstOrDefault(pair =>
            string.Equals(pair.Key, providerName, StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(match.Value))
        {
            throw new MarketDataProviderException($"Asset '{asset.Id}' has no {providerName} symbol mapping.");
        }

        return match.Value;
    }

    private static void ValidateRequest(MarketHistoryRequest request)
    {
        if (request.Assets.Count is < 1 or > MaximumAssetsPerSync
            || request.To < request.From
            || request.From < MinimumRequestDate)
        {
            throw new ArgumentException("Invalid Twelve Data history request.", nameof(request));
        }
    }

    private async Task WaitForBasicQuotaAsync(int credits, CancellationToken cancellationToken)
    {
        await _quotaGate.WaitAsync(cancellationToken);
        try
        {
            while (true)
            {
                var now = DateTimeOffset.UtcNow;
                var cutoff = now - BasicQuotaWindow;
                while (_creditReservations.TryPeek(out var reservedAt) && reservedAt <= cutoff)
                {
                    _creditReservations.Dequeue();
                }

                if (_creditReservations.Count + credits <= MaximumSymbolsPerRequest)
                {
                    for (var index = 0; index < credits; index++)
                    {
                        _creditReservations.Enqueue(now);
                    }

                    return;
                }

                var delay = _creditReservations.Peek() + BasicQuotaWindow - now;
                await Task.Delay(delay > TimeSpan.Zero ? delay : TimeSpan.FromMilliseconds(1), cancellationToken);
            }
        }
        finally
        {
            _quotaGate.Release();
        }
    }

    private static string? GetHeader(HttpResponseMessage response, string name)
    {
        return response.Headers.TryGetValues(name, out var values)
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
