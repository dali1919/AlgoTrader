using System.Globalization;
using System.Text.RegularExpressions;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.HostV6;

public sealed class StooqMarketDataProvider(HttpClient http, string apiKey = "") : IMarketDataProvider
{
    private static readonly CultureInfo InvariantCulture = CultureInfo.InvariantCulture;

    public string Name => "Stooq";

    public async Task<IReadOnlyList<MarketBarInput>> GetDailyBarsAsync(
        string assetSymbol,
        string providerSymbol,
        CancellationToken cancellationToken)
    {
        if (!Regex.IsMatch(providerSymbol, @"^\^?[a-zA-Z0-9.\-]{1,24}$"))
        {
            throw new ArgumentException("Invalid Stooq symbol", nameof(providerSymbol));
        }

        var url = $"https://stooq.com/q/d/l/?s={Uri.EscapeDataString(providerSymbol)}&i=d";
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            url += $"&apikey={Uri.EscapeDataString(apiKey)}";
        }

        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        var csv = await response.Content.ReadAsStringAsync(cancellationToken);
        var bars = ParseDailyCsv(csv, assetSymbol, DateTimeOffset.UtcNow);
        if (bars.Count == 0)
        {
            throw new InvalidDataException($"Stooq returned no valid daily bars for {providerSymbol}");
        }

        return bars;
    }

    public static IReadOnlyList<MarketBarInput> ParseDailyCsv(
        string csv,
        string assetSymbol,
        DateTimeOffset availableThroughUtc)
    {
        var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2 ||
            !lines[0].StartsWith("Date,Open,High,Low,Close,Volume", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "Stooq did not return the expected daily OHLCV CSV. The symbol may be unsupported, or the download may require an API key or browser verification.");
        }

        var bars = new List<MarketBarInput>();
        foreach (var line in lines.Skip(1))
        {
            var cells = line.Trim().Split(',');
            if (cells.Length < 6 ||
                !DateTime.TryParseExact(cells[0], "yyyy-MM-dd", InvariantCulture, DateTimeStyles.None, out var day) ||
                !double.TryParse(cells[1], NumberStyles.Float, InvariantCulture, out var open) ||
                !double.TryParse(cells[2], NumberStyles.Float, InvariantCulture, out var high) ||
                !double.TryParse(cells[3], NumberStyles.Float, InvariantCulture, out var low) ||
                !double.TryParse(cells[4], NumberStyles.Float, InvariantCulture, out var close) ||
                !double.TryParse(cells[5], NumberStyles.Float, InvariantCulture, out var volume))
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

            // Stooq supplies daily session dates but no release timestamp; use a conservative UTC session boundary.
            var timestamp = new DateTimeOffset(day.Date.AddHours(23), TimeSpan.Zero);
            if (timestamp > availableThroughUtc)
            {
                continue;
            }

            bars.Add(new MarketBarInput(
                assetSymbol,
                timestamp,
                open,
                high,
                low,
                close,
                volume));
        }

        return bars;
    }
}
