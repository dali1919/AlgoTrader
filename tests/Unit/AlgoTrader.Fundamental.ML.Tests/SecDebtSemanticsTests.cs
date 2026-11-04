using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecDebtSemanticsTests
{
    [TestCase(DebtTestSource.Cik)]
    [TestCase("0007654321")]
    public void ParseSec_ReportedCurrentAggregate_ExcludesNoteMaturitiesForAnyIssuer(string cik)
    {
        var facts = FundamentalSourceParser.ParseSec(DebtTestSource.Json(cik: cik), cik, DebtTestSource.Observed.AddDays(-1),
            "company-hash", debtCalculationSources: [DebtTestSource.Capture(cik: cik)]);

        Assert.That(facts.Single(fact => fact.Concept == "Debt").Value, Is.EqualTo(1000));
        Assert.That(facts.Single(fact => fact.Concept == "Debt").FirstObservedAt, Is.EqualTo(DebtTestSource.Observed));
        Assert.That(facts.Single(fact => fact.Concept == FundamentalFeatureSnapshot.DebtQualificationConcept).Value, Is.EqualTo(1));
    }

    [Test]
    public void ParseSec_DisjointCurrentSiblings_AddsEachOnce()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["ShortTermBorrowings"] = 70;
        amounts["LongTermDebtCurrent"] = 30;
        var edges = DebtTestSource.Edges().Append(("LiabilitiesCurrent", "LongTermDebtCurrent", 1m)).ToArray();

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(DebtTestSource.Network(edges)));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Components, Has.Length.EqualTo(3));
    }

    [TestCase("missing-current", "MissingOrConflicting")]
    [TestCase("negative", "UnqualifiedDebtScopeOrSign")]
    [TestCase("unbalanced", "Unreconciled")]
    [TestCase("mixed-lease", "MixedDebtAndLeaseScope")]
    [TestCase("unmapped", "UnmappedDebtScope")]
    [TestCase("overlap", "OverlappingDebt")]
    [TestCase("cycle", "OverlappingOrCyclic")]
    public void ParseSec_UnsafePartition_QuarantinesInsteadOfGuessing(string scenario, string reason)
    {
        var amounts = DebtTestSource.Amounts();
        var edges = DebtTestSource.Edges();
        switch (scenario)
        {
            case "missing-current": amounts.Remove("ShortTermBorrowings"); break;
            case "negative": amounts["ShortTermBorrowings"] = -100; amounts["OtherLiabilitiesCurrent"] = 600; break;
            case "unbalanced": amounts["LiabilitiesCurrent"] = 501; break;
            case "mixed-lease":
            case "unmapped":
                var replacement = scenario == "mixed-lease" ? "LongTermDebtAndCapitalLeaseObligations" : "LongTermDebt";
                amounts[replacement] = 900;
                edges = edges.Select(edge => (edge.Parent, edge.Child == "LongTermDebtNoncurrent" ? replacement : edge.Child, edge.Weight)).ToArray();
                break;
            case "overlap":
                amounts["OtherLiabilitiesCurrent"] = 340;
                amounts["ShortTermDebtCurrent"] = 40;
                edges = edges.Concat(new[] { ("LiabilitiesCurrent", "LongTermDebtCurrent", 1m),
                    ("ShortTermBorrowings", "LongTermDebtCurrent", 1m), ("ShortTermBorrowings", "ShortTermDebtCurrent", 1m) }).ToArray();
                break;
            case "cycle": edges = edges.Append(("OtherLiabilitiesCurrent", "LiabilitiesCurrent", 0.8m)).ToArray(); break;
        }

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(DebtTestSource.Network(edges)));

        Assert.That(result.Debt, Is.Null);
        Assert.That(result.Status, Does.StartWith(reason));
    }

    [TestCase("EUR", "2023-12-31", DebtTestSource.Accession)]
    [TestCase("USD", "2023-09-30", DebtTestSource.Accession)]
    [TestCase("USD", "2023-12-31", "0001234567-24-000099")]
    public void ParseSec_IncompatibleContexts_DoesNotCombine(string unit, string end, string accession)
    {
        var result = DebtTestSource.Resolve(DebtTestSource.Json(changed: "ShortTermBorrowings", unit: unit, end: end, accession: accession), DebtTestSource.Capture());

        Assert.That(result.Debt, Is.Null);
    }

    [Test]
    public void ParseSec_ExplicitZero_DoesNotConfuseZeroWithAbsence()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["ShortTermBorrowings"] = 0;
        amounts["OtherLiabilitiesCurrent"] = 500;

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture());

        Assert.That(result.Debt, Is.EqualTo(900));
    }

    [Test]
    public void ParseSec_LeaseInsideStandardNamedAggregate_UsesChildrenInsteadOfItsName()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["FinanceLeaseLiabilityCurrent"] = 40;
        var edges = DebtTestSource.Edges().Concat(new[] { ("ShortTermBorrowings", "LongTermDebtCurrent", 1m),
            ("ShortTermBorrowings", "FinanceLeaseLiabilityCurrent", 1m) }).ToArray();

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(DebtTestSource.Network(edges)));

        Assert.That(result.Debt, Is.EqualTo(960));
    }

    [Test]
    public void ParseSec_UnboundNonDebtCaption_IsReportedWithoutInventingAnAmount()
    {
        var edges = DebtTestSource.Edges().Append(("LiabilitiesAndStockholdersEquity", "CommitmentsAndContingencies", 1m)).ToArray();

        var result = DebtTestSource.Resolve(null, DebtTestSource.Capture(DebtTestSource.Network(edges)));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Reason, Does.Contain("UnboundNonDebt"));
    }

    [TestCase("hash")]
    [TestCase("url")]
    [TestCase("duplicate")]
    public void ParseSec_ContradictoryEvidenceIdentity_RejectsInput(string scenario)
    {
        var source = DebtTestSource.Capture();
        var sources = scenario == "duplicate" ? new[] { source, source } : new[]
        {
            scenario == "hash" ? source with { Sha256 = "bad" } : source with { Url = "https://www.sec.gov/Archives/other/foreign.xml" }
        };

        Assert.Throws<ArgumentException>(() => DebtTestSource.Resolve(null, sources));
    }

    [TestCase("<broken>")]
    [TestCase("<!DOCTYPE root [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><root>&x;</root>")]
    public void ParseSec_InvalidXml_QuarantinesWithoutDereferencing(string xml)
    {
        var result = DebtTestSource.Resolve(null, DebtTestSource.Capture(xml));

        Assert.That(result.Status, Is.EqualTo("InvalidCalculationNetwork"));
    }

    [Test]
    public void ParseSec_AccessionList_CannotAuthorizeAnUnprovenTotal()
    {
        Assert.Throws<ArgumentException>(() => FundamentalSourceParser.ParseSec(DebtTestSource.Json(), DebtTestSource.Cik,
            DebtTestSource.Observed, "company-hash", reviewedDebtTotalAccessions: [DebtTestSource.Accession]));
    }

    [Test]
    public void ParseSec_PublicationAndObservationCutoffs_RemainStrict()
    {
        var facts = FundamentalSourceParser.ParseSec(DebtTestSource.Json(), DebtTestSource.Cik, DebtTestSource.Observed.AddDays(-1),
            "company-hash", debtCalculationSources: [DebtTestSource.Capture()]);
        var debt = facts.Single(fact => fact.Concept == "Debt");

        Assert.That(FundamentalAsOfReader.Read(facts, DebtTestSource.Cik, debt.AvailableFrom, FundamentalKnowledgeMode.HistoricalReconstruction)
            .Any(fact => fact.Concept == "Debt"), Is.False);
        Assert.That(FundamentalAsOfReader.Read(facts, DebtTestSource.Cik, DebtTestSource.Observed, FundamentalKnowledgeMode.StrictObservedAsOf)
            .Any(fact => fact.Concept == "Debt"), Is.False);
        Assert.That(FundamentalAsOfReader.Read(facts, DebtTestSource.Cik, DebtTestSource.Observed.AddTicks(1), FundamentalKnowledgeMode.StrictObservedAsOf)
            .Single(fact => fact.Concept == "Debt").Value, Is.EqualTo(1000));
    }

    [Test]
    public void ParseSec_SameRoleSplitAcrossLinks_CombinesItsEffectiveRelationships()
    {
        var edges = DebtTestSource.Edges();
        var a = DebtTestSource.Network(edges.Where(edge => edge.Parent != "LiabilitiesCurrent").ToArray());
        var b = DebtTestSource.Network(edges.Where(edge => edge.Parent == "LiabilitiesCurrent").ToArray());

        var result = DebtTestSource.Resolve(null, DebtTestSource.Capture(DebtTestSource.Combine(a, b)));

        Assert.That(result.Debt, Is.EqualTo(1000));
    }

    [Test]
    public void ParseSec_ProhibitionInAnotherLinkOfSameRole_CannotBeIgnored()
    {
        var prohibition = DebtTestSource.Network([("LiabilitiesCurrent", "ShortTermBorrowings", 1m)])
            .Replace("weight='1'", "weight='1' priority='1' use='prohibited'");

        var result = DebtTestSource.Resolve(null, DebtTestSource.Capture(DebtTestSource.Combine(DebtTestSource.Network(), prohibition)));

        Assert.That(result.Debt, Is.Null);
    }
}
