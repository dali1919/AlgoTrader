using AlgoTrader.Fundamental.Sources;
using AlgoTrader.Fundamental.Features;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecIncomeSemanticsTests
{
    private static string Concept(string tag, double value, string accession = "a") =>
        "\"" + tag + "\":{\"units\":{\"USD\":[{\"start\":\"2023-01-01\",\"end\":\"2023-12-31\",\"val\":"
        + value.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"accn\":\"" + accession
        + "\",\"filed\":\"2024-02-01\",\"form\":\"10-K\"}]}}";

    private static string Document(params string[] concepts) => "{\"cik\":2969,\"facts\":{\"us-gaap\":{" + string.Join(',', concepts) + "}}}";

    [Test]
    public void ParseSec_ConsolidatedProfitAlone_DoesNotPretendToBeParentIncome()
    {
        var facts = FundamentalSourceParser.ParseSec(Document(Concept("ProfitLoss", 100)), "0000002969", DateTimeOffset.UtcNow, "hash");

        Assert.That(facts.Where(fact => fact.Concept == "NetIncome"), Is.Empty);
    }

    [TestCase(10, 90)]
    [TestCase(0, 100)]
    [TestCase(-10, 110)]
    public void ParseSec_ExplicitSignedMinorityInterest_DerivesParentIncome(double minority, double expected)
    {
        var json = Document(Concept("ProfitLoss", 100), Concept("NetIncomeLossAttributableToNoncontrollingInterest", minority));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", DateTimeOffset.UtcNow, "raw-hash");

        Assert.That(facts.Single(fact => fact.Concept == "NetIncome").Value, Is.EqualTo(expected));
        Assert.That(facts.Single(fact => fact.Concept == "NetIncome").SourceHash, Is.Not.EqualTo("raw-hash"));
    }

    [Test]
    public void ParseSec_MinorityInterestInAnotherFiling_DoesNotJoinPeriodsAcrossVersions()
    {
        var json = Document(Concept("ProfitLoss", 100), Concept("NetIncomeLossAttributableToNoncontrollingInterest", 10, "b"));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", DateTimeOffset.UtcNow, "hash");

        Assert.That(facts.Where(fact => fact.Concept == "NetIncome"), Is.Empty);
    }

    [Test]
    public void ParseSec_DirectParentIncome_RemainsAuthoritative()
    {
        var json = Document(Concept("NetIncomeLoss", 90), Concept("ProfitLoss", 100), Concept("NetIncomeLossAttributableToNoncontrollingInterest", 10));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", DateTimeOffset.UtcNow, "raw-hash");

        Assert.That(facts.Single(fact => fact.Concept == "NetIncome").Value, Is.EqualTo(90));
        Assert.That(facts.Single(fact => fact.Concept == "NetIncome").SourceHash, Is.EqualTo("raw-hash"));
    }
    [Test]
    public void Build_ParentIncomeContract_UsesNewSemanticProfile()
    {
        var snapshot = new CorporateFeatureBuilder().Build("A", "0000002969", DateTimeOffset.UtcNow,
            [], FundamentalKnowledgeMode.HistoricalReconstruction);

        Assert.That(snapshot.Profile, Is.EqualTo("Corporate-Compact-v2"));
    }
}
