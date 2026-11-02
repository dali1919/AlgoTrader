using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecDebtQualificationTests
{
    [Test]
    public void ParseSec_CompleteArithmeticWithoutStatementEvidence_DoesNotQualifyDebt()
    {
        const string json = """
        {"cik":1932393,"facts":{"us-gaap":{
          "Assets":{"units":{"USD":[{"end":"2023-12-31","val":32000,"accn":"a","filed":"2024-04-30","form":"10-Q"}]}},
          "LongTermDebtCurrent":{"units":{"USD":[{"end":"2023-12-31","val":1002,"accn":"a","filed":"2024-04-30","form":"10-Q"}]}},
          "LongTermDebtNoncurrent":{"units":{"USD":[{"end":"2023-12-31","val":8436,"accn":"a","filed":"2024-04-30","form":"10-Q"}]}},
          "ShortTermBorrowings":{"units":{"USD":[{"end":"2023-12-31","val":1006,"accn":"a","filed":"2024-04-30","form":"10-Q"}]}}
        }}}
        """;

        var facts = FundamentalSourceParser.ParseSec(json, "0001932393", DateTimeOffset.Parse("2026-11-02T00:00:00Z"),
            "capture", ["DebtCurrent", "DebtNoncurrent", "ShortTermBorrowings"]);

        Assert.That(facts.Any(fact => fact.Concept == "Debt"), Is.False,
            "Complete tag arithmetic is not proof of a disjoint accounting partition.");
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Build_UnqualifiedOrRevokedDebt_LeavesDebtMissing(bool revoked)
    {
        var publication = DateTimeOffset.Parse("2024-02-01T05:00:00Z");
        var end = new DateOnly(2023, 12, 31);
        FundamentalFactVersion Fact(string concept, double value, string version = "a") => new("issuer", concept, "USD",
            concept == "Revenue" ? new DateOnly(2023, 1, 1) : null, end, value, publication, publication, version, "hash");
        var facts = new List<FundamentalFactVersion> { Fact("Revenue", 100), Fact("Assets", 200), Fact("Debt", 50) };
        if (revoked)
        {
            facts.Add(Fact(FundamentalFeatureSnapshot.DebtQualificationConcept, 1) with { Unit = "binary" });
            facts.Add(Fact(FundamentalFeatureSnapshot.DebtQualificationConcept, 0, "b") with { Unit = "binary", AvailableFrom = publication.AddDays(1) });
        }

        var result = new CorporateFeatureBuilder().Build("asset", "issuer", publication.AddDays(20), facts.ToArray(),
            FundamentalKnowledgeMode.HistoricalReconstruction);

        Assert.That(result.Values[3], Is.Null);
    }
}
