using AlgoTrader.Prediction;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class EvidenceVerifierQualityTests
{
    private static readonly DateTimeOffset AsOf = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void Assess_RequiresIndependentExactQuotesAndPrimarySource()
    {
        var observations = new[]
        {
            Observation("doc-a", "https://www.federalreserve.gov/policy", "rate decision", true, "up", AsOf.AddDays(-2)),
            Observation("doc-b", "https://www.ecb.europa.eu/policy", "rate decision", false, "up", AsOf.AddDays(-1)),
            Observation("future", "https://www.bankofengland.co.uk/policy", "future quote", true, "up", AsOf.AddDays(1)),
            Observation("bad", "http://example.org/policy", "not in corpus", true, "down", AsOf.AddDays(-1))
        };
        var corpus = new Dictionary<string, string>
        {
            ["doc-a"] = "rate decision maintained",
            ["doc-b"] = "rate decision maintained",
            ["future"] = "future quote",
            ["bad"] = "different text"
        };

        var verified = EvidenceVerifier.Assess("policy", observations[..2], corpus, AsOf);
        Assert.That(verified.Verified, Is.True);

        var assessment = EvidenceVerifier.Assess("policy", observations, corpus, AsOf);

        Assert.That(assessment.Verified, Is.False);
        Assert.That(assessment.IndependentSources, Is.EqualTo(2));
        Assert.That(assessment.HasPrimarySource, Is.True);
        Assert.That(assessment.EvidenceIds, Is.EquivalentTo(new[] { "doc-a", "doc-b" }));
        Assert.That(assessment.Warnings, Does.Contain("Some evidence quotes could not be verified"));
    }

    [Test]
    public void Assess_ReportsContradictionsAndInsufficientSources()
    {
        var observations = new[]
        {
            Observation("first", "https://one.example.org/rates", "rate fell", false, "down", AsOf),
            Observation("second", "https://two.example.org/rates", "rate rose", false, "up", AsOf)
        };
        var corpus = new Dictionary<string, string>
        {
            ["first"] = "rate fell",
            ["second"] = "rate rose"
        };

        var assessment = EvidenceVerifier.Assess("policy", observations, corpus, AsOf);

        Assert.That(assessment.Verified, Is.False);
        Assert.That(assessment.Warnings, Does.Contain("Insufficient independent domains"));
        Assert.That(assessment.Warnings, Does.Contain("No primary source"));
        Assert.That(assessment.Warnings, Does.Contain("Contradictory directions; manual review required"));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            EvidenceVerifier.Assess("policy", observations, corpus, AsOf, minIndependentSources: 1));
    }

    private static EvidenceObservation Observation(
        string id,
        string url,
        string quote,
        bool primary,
        string direction,
        DateTimeOffset firstSeen) =>
        new(id, url, quote, "policy", direction, firstSeen, primary, "hash-" + id);
}
