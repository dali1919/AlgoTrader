using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.HostV6;

public sealed class AlphaVantageMarketDataProvider(HttpClient http, string apiKey) : IMarketDataProvider
{
    private static readonly CultureInfo InvariantCulture = CultureInfo.InvariantCulture;
    private const string DailySeriesProperty = "Time Series (Daily)";
    private static readonly TimeSpan MinimumRequestInterval = TimeSpan.FromSeconds(15);
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private DateTimeOffset _lastRequestStartedAt = DateTimeOffset.MinValue;
    private static readonly Regex SupportedSymbol = new(@"^[A-Za-z0-9][A-Za-z0-9.\-]{0,31}$", RegexOptions.Compiled);

    public string Name => "AlphaVantage";

    public async Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(
        string assetSymbol,
        string providerSymbol,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Alpha Vantage API key is not configured. Set ALPHAVANTAGE_API_KEY.");
        }

        if (!SupportedSymbol.IsMatch(providerSymbol))
        {
            throw new ArgumentException("Invalid Alpha Vantage symbol", nameof(providerSymbol));
        }

        var query = $"function=TIME_SERIES_DAILY&symbol={Uri.EscapeDataString(providerSymbol)}&outputsize=compact&apikey={Uri.EscapeDataString(apiKey)}";
        using var response = await SendDailyRequestAsync(
            new Uri("https://www.alphavantage.co/query?" + query),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is > 8_000_000)
        {
            throw new InvalidDataException("Alpha Vantage response exceeds the 8 MB size limit");
        }

        var json = await response.Content.ReadAsStringAsync(cancellationToken);
        if (json.Length > 8_000_000)
        {
            throw new InvalidDataException("Alpha Vantage response exceeds the 8 MB size limit");
        }

        var bars = ParseDailyJson(json, assetSymbol, DateTimeOffset.UtcNow);
        if (bars.Count == 0)
        {
            throw new InvalidDataException($"Alpha Vantage returned no valid daily bars for {providerSymbol}");
        }

        return bars;
    }

    private async Task<HttpResponseMessage> SendDailyRequestAsync(Uri uri, CancellationToken cancellationToken)
    {
        await _requestGate.WaitAsync(cancellationToken);
        try
        {
            var delay = MinimumRequestInterval - (DateTimeOffset.UtcNow - _lastRequestStartedAt);
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
            }

            _lastRequestStartedAt = DateTimeOffset.UtcNow;
            return await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        finally
        {
            _requestGate.Release();
        }
    }

    public static IReadOnlyList<MarketBarInput> ParseDailyJson(
        string json,
        string assetSymbol,
        DateTimeOffset availableThroughUtc)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Alpha Vantage returned an unexpected JSON response");
        }

        if (!root.TryGetProperty(DailySeriesProperty, out var timeSeries) ||
            timeSeries.ValueKind != JsonValueKind.Object)
        {
            var message = new[] { "Error Message", "Note", "Information" }
                .Select(name => root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()
                    : null)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            throw new InvalidDataException(string.IsNullOrWhiteSpace(message)
                ? "Alpha Vantage response did not contain a daily time series"
                : $"Alpha Vantage response: {message}");
        }

        var bars = new List<MarketBarInput>();
        foreach (var day in timeSeries.EnumerateObject())
        {
            if (!DateTime.TryParseExact(day.Name, "yyyy-MM-dd", InvariantCulture, DateTimeStyles.None, out var date) ||
                !TryReadNumber(day.Value, "1. open", out var open) ||
                !TryReadNumber(day.Value, "2. high", out var high) ||
                !TryReadNumber(day.Value, "3. low", out var low) ||
                !TryReadNumber(day.Value, "4. close", out var close) ||
                !TryReadNumber(day.Value, "5. volume", out var volume))
            {
                continue;
            }

            if (!new[] { open, high, low, close, volume }.All(double.IsFinite) ||
                close <= 0 ||
                open <= 0 ||
                high < Math.Max(open, close) ||
                low > Math.Min(open, close) ||
                low <= 0 ||
                volume < 0)
            {
                continue;
            }

            // Alpha Vantage daily candles provide a session date, not an intraday publication time.
            var timestamp = new DateTimeOffset(date.Date.AddHours(23), TimeSpan.Zero);
            if (timestamp > availableThroughUtc)
            {
                continue;
            }

            bars.Add(new MarketBarInput(assetSymbol, timestamp, open, high, low, close, volume));
        }

        return bars.OrderBy(bar => bar.TimestampUtc).ToArray();
    }

    private static bool TryReadNumber(JsonElement row, string property, out double value)
    {
        value = default;
        return row.ValueKind == JsonValueKind.Object &&
               row.TryGetProperty(property, out var field) &&
               field.ValueKind == JsonValueKind.String &&
               double.TryParse(field.GetString(), NumberStyles.Float, InvariantCulture, out value);
    }
}
