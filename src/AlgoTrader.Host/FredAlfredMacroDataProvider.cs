using System.Globalization;
using System.Text.Json;

namespace AlgoTrader.HostV6;

public sealed class FredAlfredMacroDataProvider(HttpClient http, string apiKey) : IMacroDataProvider
{
    private static readonly CultureInfo InvariantCulture = CultureInfo.InvariantCulture;

    public string Name => "FredAlfred";

    public async Task<IReadOnlyList<MacroDataObservation>> GetObservationsAsync(
        string series,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("Set the free FRED_API_KEY environment variable to enable FRED/ALFRED ingestion");
        }

        if (!System.Text.RegularExpressions.Regex.IsMatch(series, "^[A-Z0-9_]{2,32}$"))
        {
            throw new ArgumentException("Invalid FRED series", nameof(series));
        }

        var url = "https://api.stlouisfed.org/fred/series/observations" +
            $"?series_id={Uri.EscapeDataString(series)}" +
            "&realtime_start=1776-07-04&realtime_end=9999-12-31" +
            "&output_type=1&file_type=json&limit=100000&sort_order=asc" +
            $"&api_key={Uri.EscapeDataString(apiKey)}";
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        return ParseObservations(payload, series);
    }

    public static IReadOnlyList<MacroDataObservation> ParseObservations(string json, string series)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("observations", out var observations) ||
            observations.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException("FRED/ALFRED response has no observations array");
        }

        var parsed = new List<MacroDataObservation>();
        foreach (var observation in observations.EnumerateArray())
        {
            var rawValue = ReadString(observation, "value");
            if (!double.TryParse(rawValue, NumberStyles.Float, InvariantCulture, out var value) ||
                !double.IsFinite(value) ||
                !DateOnly.TryParseExact(ReadString(observation, "date"), "yyyy-MM-dd", InvariantCulture, DateTimeStyles.None, out var observationDate) ||
                !DateOnly.TryParseExact(ReadString(observation, "realtime_start"), "yyyy-MM-dd", InvariantCulture, DateTimeStyles.None, out var vintageDate))
            {
                continue;
            }

            // ALFRED reports the vintage date without an intraday release time.
            // Applying it from the following UTC day avoids using a revision too early.
            var availableAt = new DateTimeOffset(vintageDate.AddDays(1).ToDateTime(new TimeOnly(23, 59)), TimeSpan.Zero);
            parsed.Add(new MacroDataObservation(
                series,
                observationDate,
                value,
                availableAt,
                "ALFRED-vintage"));
        }

        return parsed
            .DistinctBy(item => (item.ObservationDate, item.AvailableAtUtc))
            .OrderBy(item => item.ObservationDate)
            .ThenBy(item => item.AvailableAtUtc)
            .ToArray();
    }

    private static string ReadString(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var property) &&
            property.ValueKind == JsonValueKind.String
                ? property.GetString() ?? string.Empty
                : string.Empty;
    }
}
