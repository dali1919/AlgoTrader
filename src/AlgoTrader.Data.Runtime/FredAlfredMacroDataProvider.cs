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

        try
        {
            return Merge(await ReadObservationPagesAsync(series, "&realtime_start=1776-07-04&realtime_end=9999-12-31&output_type=1", cancellationToken));
        }
        catch (FredVintageLimitException)
        {
            // Explicit vintage dates avoid inventing release dates at arbitrary time-window boundaries.
            var dates = await ReadVintageDatesAsync(series, cancellationToken);
            var rows = new List<MacroDataObservation>();
            foreach (var batch in dates.Chunk(250))
            {
                var selected = Uri.EscapeDataString(string.Join(",", batch));
                rows.AddRange(await ReadObservationPagesAsync(series, "&output_type=1&vintage_dates=" + selected, cancellationToken));
            }

            // A scoped response can clip an unchanged period to the first requested vintage.
            // Do not publish these repeated batch baselines as new economic releases.
            return Merge(rows).GroupBy(row => row.ObservationDate).SelectMany(KeepValueChanges).ToArray();
        }
    }

    private async Task<List<MacroDataObservation>> ReadObservationPagesAsync(string series, string parameters, CancellationToken cancellationToken)
    {
        var rows = new List<MacroDataObservation>();
        var offset = 0;
        int? expectedCount = null;
        do
        {
            using var page = await GetPageAsync("observations", series, parameters, offset, cancellationToken);
            if (!page.RootElement.TryGetProperty("observations", out var observations) || observations.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("FRED response has no observations array.");
            }
            rows.AddRange(ParseObservations(page.RootElement.GetRawText(), series));
            if (!Advance(page.RootElement, observations.GetArrayLength(), ref offset, ref expectedCount))
            {
                return rows;
            }
        }
        while (true);
    }

    private async Task<string[]> ReadVintageDatesAsync(string series, CancellationToken cancellationToken)
    {
        var dates = new List<string>();
        var offset = 0;
        int? expectedCount = null;
        do
        {
            using var page = await GetPageAsync("vintagedates", series, "&realtime_start=1776-07-04&realtime_end=9999-12-31", offset, cancellationToken);
            if (!page.RootElement.TryGetProperty("vintage_dates", out var values) || values.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("FRED response has no vintage dates.");
            }
            foreach (var value in values.EnumerateArray())
            {
                if (value.ValueKind != JsonValueKind.String || !DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", InvariantCulture, DateTimeStyles.None, out _))
                {
                    throw new InvalidDataException("Invalid FRED vintage date.");
                }
                dates.Add(value.GetString()!);
            }
            if (!Advance(page.RootElement, values.GetArrayLength(), ref offset, ref expectedCount))
            {
                return dates.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
            }
        }
        while (true);
    }

    private async Task<JsonDocument> GetPageAsync(string endpoint, string series, string parameters, int offset, CancellationToken cancellationToken)
    {
        var limit = endpoint == "vintagedates" ? 10000 : 100000;
        var url = "https://api.stlouisfed.org/fred/series/" + endpoint
            + "?series_id=" + Uri.EscapeDataString(series) + parameters
            + "&file_type=json&sort_order=asc&limit=" + limit.ToString(InvariantCulture)
            + "&offset=" + offset.ToString(InvariantCulture) + "&api_key=" + Uri.EscapeDataString(apiKey);
        using var response = await SendWithRetryAsync(url, cancellationToken);
        var payload = await response.Content.ReadAsStringAsync(cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest
            && payload.Contains("vintage", StringComparison.OrdinalIgnoreCase)
            && payload.Contains("maximum", StringComparison.OrdinalIgnoreCase))
        {
            throw new FredVintageLimitException();
        }
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(payload);
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(string url, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage response;
            try
            {
                response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            }
            catch (HttpRequestException) when (attempt < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt + 1), cancellationToken);
                continue;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && attempt < 2)
            {
                await Task.Delay(TimeSpan.FromSeconds(attempt + 1), cancellationToken);
                continue;
            }
            var throttled = response.StatusCode == System.Net.HttpStatusCode.TooManyRequests;
            if (attempt >= 2 || (!throttled && (int)response.StatusCode < 500))
            {
                return response;
            }
            var retryAfter = response.Headers.RetryAfter;
            var delay = TimeSpan.FromSeconds(throttled ? 60 : attempt + 1);
            if (retryAfter?.Delta is { } duration)
            {
                delay = duration;
            }
            else if (retryAfter?.Date is { } date)
            {
                delay = date - DateTimeOffset.UtcNow;
            }
            if (delay > TimeSpan.FromMinutes(1))
            {
                // Do not violate a longer upstream cooling-off period with an early retry.
                return response;
            }
            response.Dispose();
            await Task.Delay(delay > TimeSpan.Zero ? delay : TimeSpan.Zero, cancellationToken);
        }
    }

    private static bool Advance(JsonElement page, int rawRows, ref int offset, ref int? expectedCount)
    {
        if (!page.TryGetProperty("count", out var count))
        {
            throw new InvalidDataException("FRED response is missing pagination metadata; history cannot be certified.");
        }

        if (!count.TryGetInt32(out var total) || total < 0 || expectedCount is { } previous && previous != total
            || !page.TryGetProperty("offset", out var position) || !position.TryGetInt32(out var receivedOffset) || receivedOffset != offset
            || !page.TryGetProperty("limit", out var size) || !size.TryGetInt32(out var pageSize) || pageSize <= 0 || rawRows > pageSize
            || rawRows > total - offset || rawRows == 0 && offset < total)
        {
            throw new InvalidDataException("FRED pagination did not progress consistently; history is incomplete.");
        }
        expectedCount = total;
        offset = checked(offset + rawRows);
        return offset < total;
    }

    private static IEnumerable<MacroDataObservation> KeepValueChanges(IEnumerable<MacroDataObservation> observations)
    {
        double? previous = null;
        foreach (var observation in observations)
        {
            if (previous is null || observation.Value != previous)
            {
                yield return observation;
            }
            previous = observation.Value;
        }
    }

    private static MacroDataObservation[] Merge(IEnumerable<MacroDataObservation> observations)
    {
        return observations.GroupBy(row => (row.ObservationDate, row.AvailableAtUtc))
            .Select(group => group.Select(row => row.Value).Distinct().Count() == 1
                ? group.First() : throw new InvalidDataException("Conflicting FRED values for the same vintage."))
            .OrderBy(row => row.ObservationDate).ThenBy(row => row.AvailableAtUtc).ToArray();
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
            var eligibilityDate = vintageDate.AddDays(1);
            if (eligibilityDate < observationDate)
            {
                // Some upstream holiday carry-forwards are dated before their observation.
                // Eligibility is conservative usage time, not a claimed publication timestamp.
                eligibilityDate = observationDate;
            }
            var availableAt = new DateTimeOffset(eligibilityDate.ToDateTime(new TimeOnly(23, 59)), TimeSpan.Zero);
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
