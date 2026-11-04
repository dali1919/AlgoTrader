using System.Text.Json;
using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecDebtCalculationFilesTests
{
    private string _directory = null!;

    [SetUp]
    public void SetUp() => _directory = Directory.CreateTempSubdirectory("debt-evidence-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_directory, true);

    private async Task<string> ManifestAsync(string kind = "valid")
    {
        var source = DebtTestSource.Capture(instance: DebtTestSource.Instance());
        await File.WriteAllTextAsync(Path.Combine(_directory, "cal.xml"), source.Xml);
        await File.WriteAllTextAsync(Path.Combine(_directory, "instance.xml"), source.InstanceXml);
        var capture = new Dictionary<string, object?>
        {
            ["accession"] = source.Accession, ["status"] = "Captured", ["path"] = "cal.xml",
            ["sha256"] = source.Sha256, ["observedAt"] = source.ObservedAt, ["url"] = source.Url,
            ["instanceStatus"] = "Captured", ["instancePath"] = "instance.xml",
            ["instanceSha256"] = source.InstanceSha256, ["instanceObservedAt"] = source.InstanceObservedAt,
            ["instanceUrl"] = source.InstanceUrl
        };
        if (kind == "blocked")
        {
            capture["status"] = "Blocked";
            capture["reason"] = "Not available from source";
        }
        if (kind == "status") { capture["status"] = "Approved"; }
        if (kind == "instanceStatus") { capture["instanceStatus"] = "Approved"; }
        if (kind == "traversal") { capture["path"] = "../outside.xml"; }
        if (kind == "absolute") { capture["path"] = Path.Combine(_directory, "cal.xml"); }
        if (kind == "instanceTraversal") { capture["instancePath"] = "../outside.xml"; }
        if (kind == "calHash") { capture["sha256"] = "tampered"; }
        if (kind == "instanceHash") { capture["instanceSha256"] = "tampered"; }
        if (kind == "noInstance") { capture.Remove("instanceStatus"); }
        var manifest = JsonSerializer.Serialize(new
        {
            cik = kind == "issuer" ? "0000000001" : DebtTestSource.Cik,
            companyFactsSha256 = kind == "companyHash" ? "different" : "company-hash",
            captures = kind == "duplicate" ? new[] { capture, capture } : new[] { capture }
        });
        var path = Path.Combine(_directory, "manifest.json");
        await File.WriteAllTextAsync(path, manifest);
        return path;
    }

    [Test]
    public async Task ReadAsync_HashBoundRealFiles_RestoresExactEvidence()
    {
        var path = await ManifestAsync();
        var sources = await SecDebtCalculationFiles.ReadAsync(path, DebtTestSource.Hash(await File.ReadAllTextAsync(path)), "company-hash", DebtTestSource.Cik);

        Assert.That(sources, Has.Length.EqualTo(1));
        Assert.That(sources[0], Is.EqualTo(DebtTestSource.Capture(instance: DebtTestSource.Instance())));
        Assert.That(DebtTestSource.Resolve(sources: sources).Debt, Is.EqualTo(1000));
    }

    [TestCase("issuer")]
    [TestCase("companyHash")]
    [TestCase("duplicate")]
    [TestCase("status")]
    [TestCase("instanceStatus")]
    [TestCase("traversal")]
    [TestCase("absolute")]
    [TestCase("instanceTraversal")]
    [TestCase("calHash")]
    [TestCase("instanceHash")]
    public async Task ReadAsync_UnboundOrEscapingEvidence_Rejects(string kind)
    {
        var path = await ManifestAsync(kind);
        var hash = DebtTestSource.Hash(await File.ReadAllTextAsync(path));

        Assert.ThrowsAsync<InvalidDataException>(async () => await SecDebtCalculationFiles.ReadAsync(path, hash, "company-hash", DebtTestSource.Cik));
    }

    [Test]
    public async Task ReadAsync_ManifestTamperedAfterHash_Rejects()
    {
        var path = await ManifestAsync();
        var hash = DebtTestSource.Hash(await File.ReadAllTextAsync(path));
        await File.AppendAllTextAsync(path, " ");

        Assert.ThrowsAsync<InvalidDataException>(async () => await SecDebtCalculationFiles.ReadAsync(path, hash, "company-hash", DebtTestSource.Cik));
    }

    [TestCase("blocked", 0)]
    [TestCase("noInstance", 1)]
    public async Task ReadAsync_ExplicitDisposition_RetainsOnlyAvailableSources(string kind, int count)
    {
        var path = await ManifestAsync(kind);
        var sources = await SecDebtCalculationFiles.ReadAsync(path, DebtTestSource.Hash(await File.ReadAllTextAsync(path)), "company-hash", DebtTestSource.Cik);

        Assert.That(sources, Has.Length.EqualTo(count));
        if (count == 1) { Assert.That(sources[0].InstanceXml, Is.Null); }
    }

    [Test]
    public async Task ReadAsync_NoManifest_LeavesQualificationUnavailable()
    {
        Assert.That(await SecDebtCalculationFiles.ReadAsync(null, null, "company-hash", DebtTestSource.Cik), Is.Empty);
        Assert.ThrowsAsync<InvalidDataException>(async () => await SecDebtCalculationFiles.ReadAsync("path", null, "company-hash", DebtTestSource.Cik));
        Assert.ThrowsAsync<InvalidDataException>(async () => await SecDebtCalculationFiles.ReadAsync(null, "hash", "company-hash", DebtTestSource.Cik));
    }
}
