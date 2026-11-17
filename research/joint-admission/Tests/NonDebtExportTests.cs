using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
using AlgoTrader.Fundamental.Features;
using ScopeStudy;
using NUnit.Framework;

namespace JointAdmission.Tests;

public sealed class NonDebtExportTests
{
    private static object RunEight(ExportFixture fixture, bool missingCashFlow = false, bool claimNine = false,
        bool canonicalEight = false, bool wrongOrder = false)
    {
        var sourceValues = new double?[] { 1, 2, missingCashFlow ? null : 3, null, 5, 6, 7, 8, 9 };
        var input = JsonSerializer.SerializeToNode(new
        {
            symbol = "TEST", firstIndex = 0, endExclusive = 300, firstSession = "2025-01-01", throughSession = "2025-10-27",
            coveredSessions = 300, complete = false,
            valuesAtStart = sourceValues,
            missing = missingCashFlow ? new[] { "DebtToAssets", "CfoToAssets" } : ["DebtToAssets"],
            snapshotAtStart = "original-synthetic-interval", decisionAtStart = "2025-01-01T21:00:00Z"
        })!;
        if (canonicalEight)
        {
            input["profile"] = CorporateFeatureProfiles.Eight;
            input["featureNames"] = JsonSerializer.SerializeToNode(wrongOrder
                ? CorporateFeatureProfiles.Names(CorporateFeatureProfiles.Eight).Reverse() : CorporateFeatureProfiles.Names(CorporateFeatureProfiles.Eight));
            input["valuesAtStart"] = JsonSerializer.SerializeToNode(sourceValues.Where((_, index) => index != 3));
            input["complete"] = !missingCashFlow;
        }
        var fundamental = fixture.Write("eight-input.jsonl", input);
        var policy = JsonSerializer.SerializeToNode(fixture.Policy with { Fundamentals = fundamental })!;
        if (!claimNine)
        {
            policy["Id"] = "joint-reconstruction-admission-p8-v1";
            policy["FundamentalProfile"] = "Corporate-NonDebt-P8-v1";
        }
        var source = fixture.Write("p8-policy.json", policy);
        return AdmissionExport.Run(Path.Combine(fixture.Root, source.Path), source.Sha256, fixture.Output);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Run_EightCompleteWithoutDebt_ExportsDistinctEightFactorRows(bool canonicalEight)
    {
        using var fixture = new ExportFixture(complete: false, badDebt: true);
        Assert.DoesNotThrow(() => RunEight(fixture, canonicalEight: canonicalEight));
        var lines = File.ReadAllLines(Path.Combine(fixture.Output, "training-63.jsonl"));
        Assert.That(lines, Has.Length.EqualTo(18));
        using var json = JsonDocument.Parse(lines[0]);
        Assert.That(json.RootElement.GetProperty("FundamentalProfile").GetString(), Is.EqualTo("Corporate-NonDebt-P8-v1"));
        Assert.That(json.RootElement.GetProperty("Fundamental").EnumerateArray().Select(v => v.GetDouble()),
            Is.EqualTo(new double[] { 1, 2, 3, 5, 6, 7, 8, 9 }));
        Assert.That(json.RootElement.TryGetProperty("DebtQualificationSha256", out _), Is.False);
        var path = Path.Combine(fixture.Output, "training-63.jsonl");
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
        Assert.That(PreparedCorpus.Read(path, hash, "Medium"), Has.Length.EqualTo(18));
        Assert.Throws<InvalidDataException>(() => PreparedCorpus.Read(path, new string('0', 64), "Medium"));
    }

    [Test]
    public void Run_CanonicalEightWrongOrder_RejectsSemanticMismatch()
    {
        using var fixture = new ExportFixture();
        Assert.Throws<InvalidDataException>(() => RunEight(fixture, canonicalEight: true, wrongOrder: true));
    }

    [Test]
    public void Run_MissingNonDebtFactor_RejectsWithoutImputation()
    {
        using var fixture = new ExportFixture();
        Assert.Throws<InvalidDataException>(() => RunEight(fixture, missingCashFlow: true));
        Assert.That(Directory.Exists(fixture.Output), Is.False);
    }

    [Test]
    public void Run_NineProfileWithoutDebt_RemainsBlocked()
    {
        using var fixture = new ExportFixture();
        Assert.Throws<InvalidDataException>(() => RunEight(fixture, claimNine: true));
    }

    [Test]
    public void Run_EightProfileWithConflictingPrices_RemainsBlocked()
    {
        using var fixture = new ExportFixture(priceConflict: true);
        Assert.Throws<InvalidDataException>(() => RunEight(fixture));
        Assert.That(Directory.Exists(fixture.Output), Is.False);
    }
}
