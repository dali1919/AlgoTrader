using System.Text.Json;
using AlgoTrader.HostV6;

namespace AlgoTrader.Tests.DataCertification.Tests;

[Category("ResearchBaseline")]
public sealed class ResearchBaselineSourceTests
{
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
        Assert.That(result.All(series => series.Points.Length == 2713), Is.True);
        Assert.That(result.All(series => series.Points[0].GrossWealth == 100), Is.True);
        Assert.Throws<InvalidDataException>(() => RetainedResearchBaselineSource.Read(bytes,
            new string('0', 64), decodedHash, DateTimeOffset.UtcNow));
        Assert.Throws<InvalidDataException>(() => RetainedResearchBaselineSource.Read(bytes,
            compressedHash, new string('0', 64), DateTimeOffset.UtcNow));
        Assert.Throws<InvalidDataException>(() => RetainedResearchBaselineSource.Read(bytes,
            compressedHash, decodedHash, DateTimeOffset.Parse("2020-01-01T00:00:00Z")));
    }
}
