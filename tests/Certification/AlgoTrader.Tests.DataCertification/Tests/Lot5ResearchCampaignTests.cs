using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;

namespace AlgoTrader.Tests.DataCertification.Tests;

public sealed class Lot5ResearchCampaignTests
{
    [Test]
    public void Replay_FrozenTenAssetCorpus_EmitsFullProductionSeriesForIndependentResearchOracle()
    {
        var root = FindRepository();
        var folder = Path.Combine(root, "docs/certification/evidence/lot2/scoped-reference-deployment/corpus");
        var bytes = File.ReadAllBytes(Path.Combine(folder, "retained-corpus.json.gz"));
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
        Assert.That(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), Is.EqualTo(manifest.RootElement.GetProperty("CompressedSha256").GetString()));
        using var stream = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var decoded = new MemoryStream();
        stream.CopyTo(decoded);
        Assert.That(Convert.ToHexString(SHA256.HashData(decoded.ToArray())).ToLowerInvariant(), Is.EqualTo(manifest.RootElement.GetProperty("UncompressedSha256").GetString()));
        using var corpus = JsonDocument.Parse(decoded.ToArray());
        var data = corpus.RootElement;
        var rows = data.GetProperty("MarketRows").EnumerateArray().Select(row => row.GetProperty("Input")).ToArray();
        var results = new List<object>();

        foreach (var instrument in data.GetProperty("Configuration").GetProperty("Instruments").EnumerateArray())
        {
            var identity = instrument.GetProperty("InstrumentId").GetString()!;
            var symbol = instrument.GetProperty("Symbol").GetString()!;
            var prices = rows.Where(row => row.GetProperty("Provider").GetString() == "TwelveData"
                    && row.GetProperty("SourceInstrumentId").GetString() == identity)
                .OrderBy(row => row.GetProperty("TimestampUtc").GetDateTimeOffset())
                .Select(row => new GrossReturnPrice(DateOnly.FromDateTime(row.GetProperty("TimestampUtc").GetDateTimeOffset().UtcDateTime), row.GetProperty("Close").GetDecimal())).ToArray();
            var actions = data.GetProperty("Actions").EnumerateArray().Where(row => row.GetProperty("InstrumentId").GetString() == identity)
                .Select(row => new GrossReturnAction(DateOnly.Parse(row.GetProperty("ExSession").GetString()!, CultureInfo.InvariantCulture),
                    decimal.Parse(row.GetProperty("SplitRatio").GetString()!, CultureInfo.InvariantCulture),
                    decimal.Parse(row.GetProperty("CashPerOldShare").GetString()!, CultureInfo.InvariantCulture))).ToArray();
            var series = GrossReinvestmentSeries.Build(prices, actions);
            results.Add(new { InstrumentId = identity, Symbol = symbol, Prices = prices, Series = series });

            Assert.That(prices, Has.Length.EqualTo(2713));
            Assert.That(series.Select(row => row.Session), Is.EqualTo(prices.Select(row => row.Session)));
        }

        Assert.That(results, Has.Count.EqualTo(10));
        var output = Path.Combine(root, "TestResults", "Lot5");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "production-series.json"), JsonSerializer.Serialize(results));
    }

    private static string FindRepository()
    {
        var directory = new DirectoryInfo(Environment.CurrentDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AlgoTrader.sln")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new InvalidOperationException("Repository root is required.");
    }
}
