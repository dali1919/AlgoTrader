using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.MarketData;

namespace AlgoTrader.HostV6;

/// <summary>Selects original primary observations against retained Yahoo close-only evidence.</summary>
public static class YahooReferenceQualifiedMarketSelector
{
    public const string PolicyVersion = "twelvedata-yahoo-vendor-eod-raw-reconstruction-v1";

    public static ReferenceQualifiedMarketSelection Select(NativeMarketObservation[] revisions, MarketDataAsset asset,
        DateTimeOffset cutoff, DateTimeOffset knownBy, byte[] referencePackage, string expectedPackageSha256,
        IReadOnlyDictionary<string, byte[]> captures, string temporalMode, InstrumentCatalogSnapshot? catalog = null)
    {
        if (temporalMode != "HistoricalReconstruction"
            || asset.PriceReconciliation is not { MinimumProviderCount: 2, CompareAdjustedClose: false, RequireKnownCloseConvention: true } policy)
        {
            throw new InvalidDataException("Yahoo reference qualification requires explicit historical reconstruction and two known-convention price sources.");
        }
        MarketPriceReconciliation.ValidatePolicy(asset);
        if (referencePackage.Length > 16 * 1024 * 1024 || !IsHash(expectedPackageSha256)
            || !string.Equals(Hash(referencePackage), expectedPackageSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Reference package checksum or size differs from the reviewed input.");
        }
        MarketCloseReferencePackage package;
        try
        {
            package = JsonSerializer.Deserialize<MarketCloseReferencePackage>(referencePackage)
                ?? throw new InvalidDataException("Missing reference package.");
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid reference package JSON.", error);
        }
        ValidatePackage(package, knownBy);
        var source = package.Sources.SingleOrDefault(row => row.InstrumentId == asset.Instrument?.Id)
            ?? throw new InvalidDataException("Reference instrument is absent.");
        if (source.Currency != asset.Currency || !asset.ProviderSymbols.TryGetValue("TwelveData", out var primarySymbol)
            || source.Symbol != primarySymbol || !captures.TryGetValue(source.CaptureSha256, out var raw)
            || raw.Length > 16 * 1024 * 1024
            || !string.Equals(Hash(raw), source.CaptureSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Reference identity or retained raw capture differs from the reviewed package.");
        }
        var prices = ReadPrices(raw, source, package.From, package.To);
        var bindings = package.Rows.Where(row => row.InstrumentId == source.InstrumentId).ToDictionary(row => row.Session);
        if (!prices.Keys.ToHashSet().SetEquals(bindings.Keys))
        {
            throw new InvalidDataException("Reference prices do not cover the exact bound session inventory.");
        }
        if (revisions.Any(row => row.Symbol != asset.Id))
        {
            throw new InvalidDataException("A native revision belongs to another research asset.");
        }
        // Native priority, revisions, temporal eligibility and dated catalog checks remain
        // unchanged. The independent financial quorum below uses primary + Yahoo, rather
        // than counting an incompatible consolidated Alpaca close as a comparable source.
        var selected = StoredMarketRevisionSelector.Select(revisions.Where(row => row.Provider == "TwelveData").ToArray(),
            asset with
            {
                PriceReconciliation = null
            }, cutoff, knownBy, catalog);
        var expected = bindings.Keys.Where(day => day <= DateOnly.FromDateTime(cutoff.UtcDateTime)).ToHashSet();
        if (selected.Length == 0 || selected.Length != expected.Count || !selected.Select(row => DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime)).ToHashSet().SetEquals(expected))
        {
            throw new InvalidDataException("Primary observations omit or add a bound reference session.");
        }
        foreach (var row in selected)
        {
            var day = DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime);
            if (row.InstrumentId != source.InstrumentId || row.SourceProviderSymbol != source.Symbol
                || string.IsNullOrWhiteSpace(row.CatalogVersionId)
                || row.CloseConvention != "ExchangeEndOfDay" || row.BarSize != "1d" || row.Adjustment != "Raw"
                || !string.Equals(row.ContentHash, bindings[day].PrimaryContentHash, StringComparison.OrdinalIgnoreCase)
                || !double.IsFinite(row.Close) || row.Close <= 0)
            {
                throw new InvalidDataException("Primary observation identity, price basis or immutable hash differs from qualification.");
            }
            MarketPriceReconciliation.Compare(row.Close, prices[day], row.Provider, "YahooFinance", policy);
        }
        return new(PolicyVersion, expectedPackageSha256.ToLowerInvariant(), selected);
    }

    private static void ValidatePackage(MarketCloseReferencePackage package, DateTimeOffset knownBy)
    {
        if (package.RuleVersion != PolicyVersion || package.TemporalMode != "HistoricalReconstruction"
            || package.PrimaryProvider != "TwelveData" || package.ReferenceProvider != "YahooFinance"
            || package.From > package.To || package.To > DateOnly.FromDateTime(package.CapturedAtUtc.UtcDateTime)
            || package.CapturedAtUtc > knownBy || package.CapturedAtUtc > DateTimeOffset.UtcNow
            || package.Sources is null || package.Sources.Length is < 1 or > 500
            || package.Rows is null || package.Rows.Length is < 1 or > 500000)
        {
            throw new InvalidDataException("Reference rule, scope, source inventory or capture availability is invalid.");
        }
        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in package.Sources)
        {
            if (source is null || string.IsNullOrWhiteSpace(source.InstrumentId) || string.IsNullOrWhiteSpace(source.Symbol)
                || source.Currency != "USD" || !IsHash(source.CaptureSha256)
                || source.CapturedAtUtc > package.CapturedAtUtc || source.CapturedAtUtc < DateTimeOffset.UnixEpoch
                || !identities.Add(source.InstrumentId))
            {
                throw new InvalidDataException("Ambiguous reference identity, currency, checksum or capture time.");
            }
        }
        var sessions = new HashSet<(string, DateOnly)>();
        foreach (var binding in package.Rows)
        {
            if (binding is null || !identities.Contains(binding.InstrumentId) || binding.Session < package.From || binding.Session > package.To
                || !IsHash(binding.PrimaryContentHash) || !sessions.Add((binding.InstrumentId, binding.Session)))
            {
                throw new InvalidDataException("Duplicate, unbound or out-of-scope primary reference binding.");
            }
        }
    }

    private static Dictionary<DateOnly, double> ReadPrices(byte[] raw, MarketCloseReferenceSource source, DateOnly from, DateOnly to)
    {
        try
        {
            using var document = JsonDocument.Parse(raw);
            var chart = document.RootElement.GetProperty("chart");
            var results = chart.GetProperty("result");
            if (chart.GetProperty("error").ValueKind != JsonValueKind.Null || results.GetArrayLength() != 1)
            {
                throw new InvalidDataException("Yahoo did not return one successful instrument response.");
            }
            var result = results[0];
            var metadata = result.GetProperty("meta");
            if (metadata.GetProperty("symbol").GetString() != source.Symbol
                || metadata.GetProperty("currency").GetString() != source.Currency
                || metadata.GetProperty("exchangeTimezoneName").GetString() != "America/New_York"
                || metadata.GetProperty("dataGranularity").GetString() != "1d")
            {
                throw new InvalidDataException("Yahoo symbol, currency or exchange timezone disagrees with scope.");
            }
            var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
            var splits = new Dictionary<DateOnly, double>();
            if (result.TryGetProperty("events", out var events) && events.TryGetProperty("splits", out var actions))
            {
                foreach (var property in actions.EnumerateObject())
                {
                    var action = property.Value;
                    var instant = DateTimeOffset.FromUnixTimeSeconds(action.GetProperty("date").GetInt64());
                    var numerator = action.GetProperty("numerator").GetDouble();
                    var denominator = action.GetProperty("denominator").GetDouble();
                    var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
                    if (!double.IsFinite(numerator) || numerator <= 0 || !double.IsFinite(denominator) || denominator <= 0
                        || instant > source.CapturedAtUtc || !splits.TryAdd(day, numerator / denominator))
                    {
                        throw new InvalidDataException("Invalid, duplicated or future Yahoo split evidence.");
                    }
                }
            }
            var timestamps = result.GetProperty("timestamp");
            var closes = result.GetProperty("indicators").GetProperty("quote")[0].GetProperty("close");
            if (timestamps.GetArrayLength() != closes.GetArrayLength())
            {
                throw new InvalidDataException("Yahoo timestamp/close arrays are not aligned.");
            }
            var output = new Dictionary<DateOnly, double>();
            for (var index = 0; index < timestamps.GetArrayLength(); index++)
            {
                var instant = DateTimeOffset.FromUnixTimeSeconds(timestamps[index].GetInt64());
                var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
                if (day < from || day > to)
                {
                    continue;
                }
                var close = closes[index].GetDouble();
                foreach (var split in splits.Where(split => split.Key > day))
                {
                    close *= split.Value;
                }
                if (!double.IsFinite(close) || close <= 0 || instant > source.CapturedAtUtc || !output.TryAdd(day, close))
                {
                    throw new InvalidDataException("Invalid, duplicate or future Yahoo daily close.");
                }
            }
            return output;
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException("Malformed Yahoo capture.", error);
        }
    }

    private static bool IsHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
