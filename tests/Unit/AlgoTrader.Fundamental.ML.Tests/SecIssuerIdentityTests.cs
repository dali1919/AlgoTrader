using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecIssuerIdentityTests
{
    [TestCase("2969")]
    [TestCase("\"2969\"")]
    [TestCase("\"0000002969\"")]
    [TestCase("\"00002969\"")]
    public void ParseSec_EquivalentIntegerOrDigitString_PreservesIssuerAndProvenance(string value)
    {
        var json = "{\"cik\":" + value + ",\"facts\":{\"us-gaap\":{\"Assets\":{\"units\":{\"USD\":[{\"end\":\"2023-12-31\",\"val\":100,\"accn\":\"a\",\"filed\":\"2024-02-01\",\"form\":\"10-K\"}]}}}}}";
        var at = DateTimeOffset.Parse("2026-10-30T00:00:00Z");

        var actual = FundamentalSourceParser.ParseSec(json, "0000002969", at, "raw-hash");

        Assert.That(actual.Single(fact => fact.Concept == FundamentalFeatureSnapshot.DebtQualificationConcept).Value, Is.Zero);
        Assert.That(actual.Any(fact => fact.Concept == "Debt"), Is.False);
        actual = actual.Where(fact => fact.Concept == "Assets").ToArray();
        Assert.That(actual, Has.Length.EqualTo(1));
        Assert.That(actual[0].Issuer, Is.EqualTo("0000002969"));
        Assert.That(actual[0].SourceHash, Is.EqualTo("raw-hash"));
        Assert.That(actual[0].FirstObservedAt, Is.EqualTo(at));
        Assert.That(actual[0].Value, Is.EqualTo(100));
    }

    [TestCase("2970")]
    [TestCase("-2969")]
    [TestCase("2969.5")]
    [TestCase("null")]
    [TestCase("true")]
    [TestCase("[]")]
    [TestCase("{}")]
    [TestCase("\"\"")]
    [TestCase("\" 2969\"")]
    [TestCase("\"+2969\"")]
    [TestCase("\"2969.0\"")]
    [TestCase("\"00000002969\"")]
    [TestCase("\"٢٩٦٩\"")]
    [TestCase("\"0000002970\"")]
    public void ParseSec_InvalidOrDifferentIdentity_RejectsBeforeReadingFacts(string value)
    {
        var json = "{\"cik\":" + value + ",\"facts\":{\"us-gaap\":{}}}";

        Assert.Throws<ArgumentException>(() => FundamentalSourceParser.ParseSec(json, "0000002969",
            DateTimeOffset.Parse("2026-10-30T00:00:00Z"), "raw-hash"));
    }
}
