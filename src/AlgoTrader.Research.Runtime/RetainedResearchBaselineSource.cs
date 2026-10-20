using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.MarketData;

namespace AlgoTrader.HostV6;

public static class RetainedResearchBaselineSource
{
    // A new corpus requires an explicitly reviewed version, not a replacement caller-supplied manifest.
    private const string ApprovedCompressedSha256 = "5d2b60f5c9bf1df38532240ee6d3b72cd1adb69ac3652f34cdf5d623fce27e39";
    private const string ApprovedDecodedSha256 = "b409340c6cc26c8532b4149912b3497e485e20eef9444c6f1c250f56f27ee34a";

    public static ResearchBaselineSeries[] Read(byte[] compressed, string compressedSha256, string decodedSha256,
        DateTimeOffset knownBy)
    {
        if (!string.Equals(compressedSha256, ApprovedCompressedSha256, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(decodedSha256, ApprovedDecodedSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The research price reference requires the approved fixed-scope trust anchors.");
        }
        if (compressed.Length > 20_000_000 || Hash(compressed) != compressedSha256.ToLowerInvariant())
        {
            throw new InvalidDataException("Frozen corpus differs from its externally retained compressed checksum.");
        }
        using var input = new GZipStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var output = new MemoryStream();
        var buffer = new byte[65536];
        int read;
        while ((read = input.Read(buffer)) > 0)
        {
            if (output.Length + read > 100_000_000)
            {
                throw new InvalidDataException("Frozen corpus exceeds the decompressed bound.");
            }
            output.Write(buffer, 0, read);
        }
        var bytes = output.ToArray();
        if (Hash(bytes) != decodedSha256.ToLowerInvariant())
        {
            throw new InvalidDataException("Decoded corpus differs from its externally retained checksum.");
        }
        using var document = JsonDocument.Parse(bytes);
        var data = document.RootElement;
        var calendar = data.GetProperty("Calendar").Deserialize<TradingCalendarSnapshot>()
            ?? throw new InvalidDataException("A frozen calendar is required.");
        TradingCalendarIntegrity.Validate(calendar);
        var catalogs = data.GetProperty("Catalogs").EnumerateArray().Select(row => row.Deserialize<InstrumentCatalogSnapshot>()
            ?? throw new InvalidDataException("A frozen catalog is required.")).ToDictionary(row => row.Id);
        var packageBytes = Encoding.UTF8.GetBytes(data.GetProperty("PriceReferencePackageText").GetString()
            ?? throw new InvalidDataException("A price reference is required."));
        var package = JsonSerializer.Deserialize<MarketCloseReferencePackage>(packageBytes)
            ?? throw new InvalidDataException("A price reference is required.");
        var captures = data.GetProperty("YahooCaptures").EnumerateArray().ToDictionary(row => row.GetProperty("Sha256").GetString()!,
            row => Encoding.UTF8.GetBytes(row.GetProperty("RawText").GetString()!));
        var native = data.GetProperty("MarketRows").EnumerateArray().Select(row =>
        {
            var bar = row.GetProperty("Input").Deserialize<MarketBarInput>()
                ?? throw new InvalidDataException("Missing market payload.");
            return new NativeMarketObservation(row.GetProperty("OriginalContentHash").GetString()!, bar.Symbol,
                bar.Provider, bar.TimestampUtc, package.CapturedAtUtc, bar.Open, bar.High, bar.Low, bar.Close, bar.Volume,
                bar.SourceInstrumentId, bar.CatalogVersionId, bar.BarSize, bar.Adjustment,
                row.GetProperty("OriginalContentHash").GetString()!, bar.SourceProviderSymbol, CloseConvention: bar.CloseConvention);
        }).ToArray();
        var result = new List<ResearchBaselineSeries>();
        foreach (var instrument in data.GetProperty("Configuration").GetProperty("Instruments").EnumerateArray())
        {
            var symbol = instrument.GetProperty("Symbol").GetString()!;
            var identity = instrument.GetProperty("InstrumentId").GetString()!;
            var rows = native.Where(row => row.Symbol == symbol).ToArray();
            var catalog = catalogs[rows[0].CatalogVersionId!];
            var definition = catalog.Instruments.Single(row => row.Id == identity);
            var asset = new MarketDataAsset(symbol, symbol, definition.Currency, "US", definition.AssetClass,
                new Dictionary<string, string> { ["TwelveData"] = symbol, ["Alpaca"] = symbol },
                definition.TradingCalendarId, package.From, definition, CatalogValidTo: package.To.AddDays(1))
            {
                PriceReconciliation = new(0.01, 0.0001, MinimumProviderCount: 2, RequireKnownCloseConvention: true)
            };
            var cutoff = new DateTimeOffset(package.To.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero);
            var selected = YahooReferenceQualifiedMarketSelector.Select(rows, asset, cutoff, knownBy,
                packageBytes, Hash(packageBytes), captures, "HistoricalReconstruction", catalog);
            var prices = selected.Observations.Select(row => new GrossReturnPrice(
                DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime), Convert.ToDecimal(row.Close))).ToArray();
            var expected = calendar.Days.Where(day => day.CloseUtc is not null && day.Date >= package.From && day.Date <= package.To)
                .Select(day => day.Date).Order().ToArray();
            if (calendar.CalendarId != definition.TradingCalendarId || !expected.SequenceEqual(prices.Select(row => row.Session)))
            {
                throw new InvalidDataException("The qualified price inventory differs from the complete reference calendar.");
            }
            var actions = data.GetProperty("Actions").EnumerateArray().Where(row => row.GetProperty("InstrumentId").GetString() == identity)
                .Select(row => new GrossReturnAction(DateOnly.Parse(row.GetProperty("ExSession").GetString()!, CultureInfo.InvariantCulture),
                    decimal.Parse(row.GetProperty("SplitRatio").GetString()!, CultureInfo.InvariantCulture),
                    decimal.Parse(row.GetProperty("CashPerOldShare").GetString()!, CultureInfo.InvariantCulture))).ToArray();
            var wealth = GrossReinvestmentSeries.Build(prices, actions);
            result.Add(new(symbol, identity, catalog.Id, calendar.CalendarId, compressedSha256.ToUpperInvariant(),
                wealth.Select(row => new ResearchSessionPoint(row.Session,
                    new(row.Session.ToDateTime(TimeOnly.MaxValue), TimeSpan.Zero), (double)row.GrossReinvestmentIndex)).ToArray()));
        }
        if (result.Count != 10 || result.Select(row => row.Symbol).Distinct(StringComparer.Ordinal).Count() != 10)
        {
            throw new InvalidDataException("The retained baseline requires the exact ten-instrument reference basket.");
        }
        return result.OrderBy(row => row.Symbol, StringComparer.Ordinal).ToArray();
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
