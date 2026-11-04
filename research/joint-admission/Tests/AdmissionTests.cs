using System.Security.Cryptography;
using System.Text;
using HistoricalQualification;
using NUnit.Framework;

namespace JointAdmission.Tests;

[TestFixture]
public sealed class AdmissionTests
{
    private static readonly DateTimeOffset Known = DateTimeOffset.Parse("2026-11-04T12:00:00Z");

    private static AdmissionPolicy Valid()
    {
        var source = new EvidenceSource("source.json", new string('a', 64), Known.AddDays(-1), []);
        var scope = new ReviewedScope("TEST", "0000000001", "test-common", "SplitAdjustedOHLCNoDividends",
            "ReviewedCommonShareContinuity", "ReviewedPriceReturnEvents", [source], source, [source],
            [new("test-common", "0000000001", "TwelveData", "TEST", new(2023, 1, 1), new(2027, 1, 1), "bound review", Known.AddDays(-1))], []);
        return new("joint-reconstruction-admission-v1", "HistoricalReconstruction", new(2023, 1, 1), new(2026, 10, 28), Known,
            source, source, [scope], []);
    }

    [Test]
    public void Validate_ReviewedReconstruction_Accepts() => Assert.DoesNotThrow(() => AdmissionGuards.Validate(Valid()));

    [Test]
    public void Validate_StrictHistoricalClaim_Rejects() => Assert.Throws<InvalidDataException>(() => AdmissionGuards.Validate(Valid() with { TemporalMode = "StrictObservedAsOf" }));

    [Test]
    public void Validate_UnknownEvents_Rejects()
    {
        var policy = Valid();
        Assert.Throws<InvalidDataException>(() => AdmissionGuards.Validate(policy with { Scopes = [policy.Scopes[0] with { EventsReview = "Unknown" }] }));
    }

    [Test]
    public void Validate_UnknownIdentity_Rejects()
    {
        var policy = Valid();
        Assert.Throws<InvalidDataException>(() => AdmissionGuards.Validate(policy with { Scopes = [policy.Scopes[0] with { IdentityReview = "Unknown" }] }));
    }

    [Test]
    public void Validate_NoPrimaryCapture_Rejects()
    {
        var policy = Valid();
        Assert.Throws<InvalidDataException>(() => AdmissionGuards.Validate(policy with { Scopes = [policy.Scopes[0] with { Primary = [] }] }));
    }

    [Test]
    public void Validate_DuplicateIssuerScope_Rejects()
    {
        var policy = Valid();
        Assert.Throws<InvalidDataException>(() => AdmissionGuards.Validate(policy with { Scopes = [policy.Scopes[0], policy.Scopes[0]] }));
    }

    [Test]
    public void Validate_CaptureAfterKnowledgeCutoff_Rejects()
    {
        var policy = Valid();
        Assert.Throws<InvalidDataException>(() => AdmissionGuards.Validate(policy with { Calendar = policy.Calendar with { ObservedAt = Known.AddSeconds(1) } }));
    }

    [TestCase(double.NaN, 10)]
    [TestCase(-1, 10)]
    [TestCase(10, 0)]
    [TestCase(100, 100.0201)]
    public void Compare_InvalidOrConflictingPrices_Rejects(double primary, double reference) =>
        Assert.Throws<InvalidDataException>(() => AdmissionGuards.Compare(primary, reference));

    [TestCase(100, 100.0199)]
    [TestCase(10, 10)]
    public void Compare_CorroboratedPrices_Accepts(double primary, double reference) =>
        Assert.DoesNotThrow(() => AdmissionGuards.Compare(primary, reference));

    [Test]
    public void Read_ModifiedBytes_Rejects()
    {
        var root = TestContext.CurrentContext.WorkDirectory;
        var name = Guid.NewGuid() + ".json";
        File.WriteAllText(Path.Combine(root, name), "changed");
        try
        {
            var source = new EvidenceSource(name, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("original"))), Known, []);
            Assert.Throws<InvalidDataException>(() => BoundEvidence.Read(root, source));
        }
        finally
        {
            File.Delete(Path.Combine(root, name));
        }
    }

    [Test]
    public void Read_RequiredDocumentTextMissing_Rejects()
    {
        var root = TestContext.CurrentContext.WorkDirectory;
        var name = Guid.NewGuid() + ".txt";
        File.WriteAllText(Path.Combine(root, name), "different security");
        try
        {
            var source = new EvidenceSource(name, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(root, name)))), Known, ["common stock"]);
            Assert.Throws<InvalidDataException>(() => BoundEvidence.Read(root, source));
        }
        finally
        {
            File.Delete(Path.Combine(root, name));
        }
    }
}
