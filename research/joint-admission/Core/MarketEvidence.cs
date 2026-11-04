using System.Globalization;
using System.Text.Json;
using AlgoTrader.Technical.ML;
using HistoricalQualification;

namespace JointAdmission;

public static class MarketEvidence
{
    public static TechnicalMlSeries[] Read(string root, ReviewedScope scope, AdmissionPolicy policy,
        IReadOnlyDictionary<DateOnly, DateTimeOffset> calendar)
    {
        var primary = new Dictionary<DateOnly, double[]>();
        foreach (var source in scope.Primary)
        {
            using var document = JsonDocument.Parse(BoundEvidence.Read(root, source));
            var meta = document.RootElement.GetProperty("meta");
            if (meta.GetProperty("symbol").GetString() != scope.Symbol || meta.GetProperty("currency").GetString() != "USD"
                || meta.GetProperty("interval").GetString() != "1day" || meta.GetProperty("type").GetString() != "Common Stock"
                || meta.GetProperty("exchange_timezone").GetString() != "America/New_York")
            {
                throw new InvalidDataException("Primary security, interval, currency or timezone differs from review.");
            }
            foreach (var item in document.RootElement.GetProperty("values").EnumerateArray())
            {
                var day = DateOnly.Parse(item.GetProperty("datetime").GetString()!, CultureInfo.InvariantCulture);
                if (day < policy.From || day > policy.Through)
                {
                    continue;
                }
                var values = new[] { "open", "high", "low", "close" }.Select(key =>
                    double.Parse(item.GetProperty(key).GetString()!, CultureInfo.InvariantCulture)).ToArray();
                if (!primary.TryAdd(day, values))
                {
                    throw new InvalidDataException("Duplicate primary sessions cannot be merged.");
                }
            }
        }
        using var reference = JsonDocument.Parse(BoundEvidence.Read(root, scope.Reference));
        var chart = reference.RootElement.GetProperty("chart");
        var results = chart.GetProperty("result");
        if (chart.GetProperty("error").ValueKind != JsonValueKind.Null || results.GetArrayLength() != 1)
        {
            throw new InvalidDataException("One successful independent Yahoo response is required.");
        }
        var result = results[0];
        var metadata = result.GetProperty("meta");
        if (metadata.GetProperty("symbol").GetString() != scope.Symbol || metadata.GetProperty("currency").GetString() != "USD"
            || metadata.GetProperty("exchangeTimezoneName").GetString() != "America/New_York"
            || metadata.GetProperty("dataGranularity").GetString() != "1d")
        {
            throw new InvalidDataException("Reference instrument, currency, timezone or granularity differs from review.");
        }
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        if (result.TryGetProperty("events", out var events))
        {
            foreach (var kind in events.EnumerateObject())
            {
                if (kind.Name == "dividends")
                {
                    continue;
                }
                foreach (var action in kind.Value.EnumerateObject())
                {
                    var instant = DateTimeOffset.FromUnixTimeSeconds(action.Value.GetProperty("date").GetInt64());
                    var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
                    // A split outside the window may still change the captured price base.
                    // This first admission contract requires an explicitly event-free base;
                    // it never invents a vendor adjustment or ignores an unknown action.
                    if (day >= policy.From && !scope.ExcludedSessions.Contains(day))
                    {
                        throw new InvalidDataException("An unreviewed noncash event affects the declared price base.");
                    }
                }
            }
        }
        var timestamps = result.GetProperty("timestamp").EnumerateArray().ToArray();
        var quote = result.GetProperty("indicators").GetProperty("quote")[0];
        var keys = new[] { "open", "high", "low", "close" };
        if (keys.Any(key => quote.GetProperty(key).GetArrayLength() != timestamps.Length))
        {
            throw new InvalidDataException("Reference OHLC and timestamp arrays must align.");
        }
        var corroborated = new HashSet<DateOnly>();
        for (var index = 0; index < timestamps.Length; index++)
        {
            var instant = DateTimeOffset.FromUnixTimeSeconds(timestamps[index].GetInt64());
            var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
            if (day < policy.From || day > policy.Through)
            {
                continue;
            }
            if (instant > scope.Reference.ObservedAt || !primary.TryGetValue(day, out var values) || !corroborated.Add(day))
            {
                throw new InvalidDataException("Missing, duplicate or future reference session.");
            }
            for (var column = 0; column < keys.Length; column++)
            {
                AdmissionGuards.Compare(values[column], quote.GetProperty(keys[column])[index].GetDouble());
            }
        }
        var expected = calendar.Keys.Where(day => policy.From <= day && day <= policy.Through).Order().ToArray();
        if (expected.Length == 0 || !corroborated.SetEquals(expected) || !primary.Keys.ToHashSet().SetEquals(expected))
        {
            throw new InvalidDataException("Both OHLC sources must cover the exact retained calendar without compression.");
        }
        var segments = new List<TechnicalMlSeries>();
        var bars = new List<TechnicalMlBar>();
        foreach (var day in expected)
        {
            if (IdentityCoverage.Resolve(scope.Registry, "TwelveData", scope.Symbol, day, policy.EvidenceCutoff) != scope.SecurityId
                || scope.Registry.Any(row => row.SecurityId == scope.SecurityId && row.IssuerCik != scope.IssuerCik))
            {
                throw new InvalidDataException("A session has unresolved, conflicting or mismatched dated security identity.");
            }
            if (scope.ExcludedSessions.Contains(day))
            {
                AddSegment();
                continue;
            }
            var prices = primary[day];
            bars.Add(new(day, calendar[day], prices[0], prices[1], prices[2], prices[3], null, false));
        }
        AddSegment();
        return segments.ToArray();

        void AddSegment()
        {
            if (bars.Count >= 220)
            {
                segments.Add(new(scope.Symbol, scope.PriceBasis, bars.ToArray(), "USD"));
            }
            bars.Clear();
        }
    }
}
