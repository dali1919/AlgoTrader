using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.HostV6;

namespace AlgoTrader.Tests.DataCertification.Tests;

[Category("ResearchBaseline")]
public sealed class ResearchBaselineSourceTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void Read_ResealedCorpus_RejectsReplacementTrustAnchors(bool changeDecodedContent)
    {
        var root = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(root, "AlgoTrader.sln")))
        {
            root = Directory.GetParent(root)?.FullName ?? throw new InvalidOperationException("Repository root is required.");
        }
        var path = Path.Combine(root, "docs/certification/evidence/lot2/scoped-reference-deployment/corpus/retained-corpus.json.gz");
        using var input = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        using var decoded = new MemoryStream();
        input.CopyTo(decoded);
        if (changeDecodedContent)
        {
            decoded.WriteByte((byte)' ');
        }
        var content = decoded.ToArray();
        // Use a compact replacement so rejection cannot be attributed to the input size bound.
        using var compact = new MemoryStream();
        using (var gzip = new GZipStream(compact, CompressionLevel.Fastest, leaveOpen: true))
        {
            gzip.Write(content);
        }
        var replacement = compact.ToArray();
        Assert.That(replacement.Length, Is.LessThan(20_000_000));
        var compressedHash = Convert.ToHexString(SHA256.HashData(replacement));
        var decodedHash = Convert.ToHexString(SHA256.HashData(content));

        Assert.Throws<InvalidDataException>(() => RetainedResearchBaselineSource.Read(replacement,
            compressedHash, decodedHash, DateTimeOffset.UtcNow));
    }

    [Test]
    public void Read_ActualFrozenCorpus_QualifiesTenGrossWealthSeriesAndRejectsTampering()
    {
        var root = Directory.GetCurrentDirectory();
        while (!File.Exists(Path.Combine(root, "AlgoTrader.sln")))
        {
            root = Directory.GetParent(root)?.FullName ?? throw new InvalidOperationException("Repository root is required.");
        }
        var folder = Path.Combine(root, "docs/certification/evidence/lot2/scoped-reference-deployment/corpus");
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "manifest.json")));
        var compressedHash = manifest.RootElement.GetProperty("CompressedSha256").GetString()!;
        var decodedHash = manifest.RootElement.GetProperty("UncompressedSha256").GetString()!;
        var bytes = File.ReadAllBytes(Path.Combine(folder, "retained-corpus.json.gz"));

        var result = RetainedResearchBaselineSource.Read(bytes, compressedHash, decodedHash, DateTimeOffset.UtcNow);

        Assert.That(result, Has.Length.EqualTo(10));
        Assert.That(result.Select(series => series.Symbol), Is.EquivalentTo(new[]
        {
            "AAPL", "XOM", "SPY", "QQQ", "VGK", "EWJ", "EWH", "SHY", "TLT", "GLD"
        }));
        Assert.That(result.All(series => series.Points.Length == 2713), Is.True);
        Assert.That(result.All(series => series.Points[0].Session == new DateOnly(2016, 1, 4)
            && series.Points[^1].Session == new DateOnly(2026, 10, 16)), Is.True);
        Assert.That(result.All(series => series.Points[0].GrossWealth == 100), Is.True);
        var corrupted = (byte[])bytes.Clone();
        corrupted[0] ^= 1;
        Assert.Throws<InvalidDataException>(() => RetainedResearchBaselineSource.Read(corrupted,
            compressedHash, decodedHash, DateTimeOffset.UtcNow));
        Assert.Throws<InvalidDataException>(() => RetainedResearchBaselineSource.Read(bytes,
            new string('0', 64), decodedHash, DateTimeOffset.UtcNow));
        Assert.Throws<InvalidDataException>(() => RetainedResearchBaselineSource.Read(bytes,
            compressedHash, new string('0', 64), DateTimeOffset.UtcNow));
        Assert.Throws<InvalidDataException>(() => RetainedResearchBaselineSource.Read(bytes,
            compressedHash, decodedHash, DateTimeOffset.Parse("2020-01-01T00:00:00Z")));
    }
}
