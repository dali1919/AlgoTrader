using System.Globalization;
using System.Text.Json;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.MarketData;

internal static class ProviderResponseParser
{
    public static IReadOnlyList<MarketBarInput> ParseDailyValues(
        JsonElement values,
        string symbol,
        DateTimeOffset availableThroughUtc,
        string openProperty,
        string highProperty,
        string lowProperty,
        string closeProperty,
        string volumeProperty,
        string dateProperty)
    {
        if (values.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var bars = new List<MarketBarInput>();
        foreach (var item in values.EnumerateArray())
        {
            if (!item.TryGetProperty(dateProperty, out var dateValue)
                || dateValue.ValueKind != JsonValueKind.String
                || !DateOnly.TryParse(dateValue.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                || !TryReadDouble(item, openProperty, out var open)
                || !TryReadDouble(item, highProperty, out var high)
                || !TryReadDouble(item, lowProperty, out var low)
                || !TryReadDouble(item, closeProperty, out var close)
                || !TryReadDouble(item, volumeProperty, out var volume))
            {
                continue;
            }

            var timestamp = new DateTimeOffset(date.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero);
            if (timestamp > availableThroughUtc
                || !IsValidBar(open, high, low, close, volume))
            {
                continue;
            }

            bars.Add(new MarketBarInput(symbol, timestamp, open, high, low, close, volume));
        }

        return bars.OrderBy(bar => bar.TimestampUtc).ToArray();
    }

    public static bool TryReadDouble(JsonElement row, string property, out double value)
    {
        value = default;
        if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty(property, out var item))
        {
            return false;
        }

        var text = item.ValueKind == JsonValueKind.String ? item.GetString() : item.ToString();
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            && double.IsFinite(value);
    }

    public static bool IsValidBar(double open, double high, double low, double close, double volume)
    {
        return open > 0
            && close > 0
            && low > 0
            && high >= Math.Max(open, close)
            && low <= Math.Min(open, close)
            && volume >= 0
            && double.IsFinite(open)
            && double.IsFinite(high)
            && double.IsFinite(low)
            && double.IsFinite(close)
            && double.IsFinite(volume);
    }

    public static void ThrowIfProviderError(JsonElement root, string providerName)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new MarketDataProviderException($"{providerName} returned a non-object JSON response.");
        }

        if (root.TryGetProperty("status", out var status)
            && status.ValueKind == JsonValueKind.String
            && string.Equals(status.GetString(), "error", StringComparison.OrdinalIgnoreCase))
        {
            var message = root.TryGetProperty("message", out var errorMessage)
                ? errorMessage.ToString()
                : "Provider returned an error.";
            throw new MarketDataProviderException($"{providerName}: {message}");
        }

        foreach (var property in new[] { "Error Message", "Note", "Information", "message" })
        {
            if (root.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(value.GetString()))
            {
                throw new MarketDataProviderException($"{providerName}: {value.GetString()}");
            }
        }
    }
}
