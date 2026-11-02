using System.Text.Json;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecDebtSemanticsTests
{
    private static readonly DateTimeOffset Observed = DateTimeOffset.Parse("2026-10-30T12:00:00Z");
    private static readonly string[] Components = ["DebtCurrent", "DebtNoncurrent", "ShortTermBorrowings"];

    private static string Source(params (string Tag, double Value, string Accession, string End, string Filed, string Unit, string? Start)[] rows)
    {
        var taxonomy = new Dictionary<string, object>();
        foreach (var concept in rows.GroupBy(row => row.Tag))
        {
            var units = new Dictionary<string, object>();
            foreach (var unit in concept.GroupBy(row => row.Unit))
            {
                units[unit.Key] = unit.Select(row =>
                {
                    var value = new Dictionary<string, object>
                    {
                        ["val"] = row.Value,
                        ["accn"] = row.Accession,
                        ["end"] = row.End,
                        ["filed"] = row.Filed,
                        ["form"] = "10-K"
                    };
                    if (row.Start is not null)
                    {
                        value["start"] = row.Start;
                    }
                    return value;
                }).ToArray();
            }
            taxonomy[concept.Key] = new
            {
                units
            };
        }
        return JsonSerializer.Serialize(new
        {
            cik = 2969,
            facts = new Dictionary<string, object> { ["us-gaap"] = taxonomy }
        });
    }

    private static (string, double, string, string, string, string, string?) Row(string tag, double value,
        string accession = "a", string end = "2023-12-31", string filed = "2024-02-01", string unit = "USD", string? start = null)
        => (tag, value, accession, end, filed, unit, start);

    [TestCase(null)]
    [TestCase("LongTermDebtCurrent")]
    [TestCase("LongTermDebtNoncurrent")]
    public void ParseSec_ReportedLongTermTotal_UsesTotalWithoutAssumingMissingSplitIsZero(string? partialTag)
    {
        var rows = new[] { Row("LongTermDebt", 100), Row("ShortTermBorrowings", 7) }.ToList();
        if (partialTag is not null)
        {
            rows.Add(Row(partialTag, 30));
        }

        var facts = FundamentalSourceParser.ParseSec(Source(rows.ToArray()), "0000002969", Observed, "capture-hash", Components, ["a"]);

        var debt = facts.Single(fact => fact.Concept == "Debt");
        Assert.That(debt.Value, Is.EqualTo(107));
        Assert.That(debt.SourceHash, Is.EqualTo("capture-hash"));
        Assert.That(debt.Version, Is.EqualTo("a"));
        Assert.That(debt.FirstObservedAt, Is.EqualTo(Observed));
        Assert.That(facts.Any(fact => fact.Concept is "DebtCurrent" or "DebtNoncurrent" && fact.Value == 0), Is.False);
    }

    [Test]
    public void ParseSec_CompleteDeclaredComponents_PreservesExistingCalculationWithoutAddingTotal()
    {
        var json = Source(Row("LongTermDebt", 110), Row("LongTermDebtCurrent", 20),
            Row("LongTermDebtNoncurrent", 80), Row("ShortTermBorrowings", 7));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", Components, ["a"]);

        Assert.That(facts.Single(fact => fact.Concept == "Debt").Value, Is.EqualTo(107));
    }

    [TestCase("CommercialPaper")]
    [TestCase("LongTermDebtAndCapitalLeaseObligations")]
    [TestCase("LongTermDebtAndCapitalLeaseObligationsIncludingCurrentMaturities")]
    public void ParseSec_IncompatibleAggregateOrShortTermProxy_DoesNotSubstitute(string tag)
    {
        var json = tag == "CommercialPaper"
            ? Source(Row("LongTermDebt", 100), Row(tag, 7))
            : Source(Row(tag, 100), Row("ShortTermBorrowings", 7));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", Components, ["a"]);

        Assert.That(facts.Any(fact => fact.Concept == "Debt"), Is.False);
    }

    [TestCase("other", "2023-12-31", "USD", null)]
    [TestCase("a", "2023-09-30", "USD", null)]
    [TestCase("a", "2023-12-31", "EUR", null)]
    [TestCase("a", "2023-12-31", "USD", "2023-01-01")]
    public void ParseSec_TotalWithMismatchedContext_DoesNotReconstruct(string accession, string end, string unit, string? start)
    {
        var json = Source(Row("LongTermDebt", 100, accession, end, unit: unit, start: start), Row("ShortTermBorrowings", 7));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", Components, ["a"]);

        Assert.That(facts.Any(fact => fact.Concept == "Debt"), Is.False);
    }

    [TestCase(-1, 7, 0)]
    [TestCase(100, -1, 0)]
    [TestCase(100, 7, 101)]
    [TestCase(100, 7, -1)]
    public void ParseSec_InvalidTotalOrPartialComponent_DoesNotReconstruct(double total, double shortTerm, double current)
    {
        var json = Source(Row("LongTermDebt", total), Row("ShortTermBorrowings", shortTerm), Row("LongTermDebtCurrent", current));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", Components, ["a"]);

        Assert.That(facts.Any(fact => fact.Concept == "Debt"), Is.False);
    }

    [Test]
    public void ParseSec_TotalFallback_PreservesPublicationAndObservationCutoffs()
    {
        var json = Source(Row("LongTermDebt", 100), Row("ShortTermBorrowings", 7, filed: "2024-02-03"));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", Components, ["a"]);
        var debt = facts.Single(fact => fact.Concept == "Debt");

        Assert.That(debt.AvailableFrom, Is.EqualTo(DateTimeOffset.Parse("2024-02-04T05:00:00Z")));
        Assert.That(FundamentalAsOfReader.Read(facts, "0000002969", debt.AvailableFrom, FundamentalKnowledgeMode.HistoricalReconstruction)
            .Any(fact => fact.Concept == "Debt"), Is.False);
        Assert.That(FundamentalAsOfReader.Read(facts, "0000002969", debt.AvailableFrom.AddTicks(1), FundamentalKnowledgeMode.HistoricalReconstruction)
            .Single(fact => fact.Concept == "Debt").Value, Is.EqualTo(107));
        Assert.That(FundamentalAsOfReader.Read(facts, "0000002969", Observed, FundamentalKnowledgeMode.StrictObservedAsOf)
            .Any(fact => fact.Concept == "Debt"), Is.False);
        Assert.That(FundamentalAsOfReader.Read(facts, "0000002969", Observed.AddTicks(1), FundamentalKnowledgeMode.StrictObservedAsOf)
            .Single(fact => fact.Concept == "Debt").Value, Is.EqualTo(107));
    }

    [Test]
    public void ParseSec_NoDeclaredDebtComponents_DoesNotEnableAutomaticDebt()
    {
        var json = Source(Row("LongTermDebt", 100), Row("ShortTermBorrowings", 7));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash");

        Assert.That(facts.Any(fact => fact.Concept == "Debt"), Is.False);
    }

    [Test]
    public void ParseSec_UnreviewedTotal_DoesNotAutomaticallyExpandCoverage()
    {
        var json = Source(Row("LongTermDebt", 9442), Row("LongTermDebtNoncurrent", 8436), Row("ShortTermBorrowings", 1006));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", Components);

        Assert.That(facts.Any(fact => fact.Concept == "Debt"), Is.False,
            "A reported total can already include the reported short-term amount, as in GEHC's 2023 filing.");
    }

    [Test]
    public void ParseSec_ReviewOfAnotherAccession_DoesNotAuthorizeCurrentFiling()
    {
        var json = Source(Row("LongTermDebt", 100), Row("ShortTermBorrowings", 7));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", Components, ["other"]);

        Assert.That(facts.Any(fact => fact.Concept == "Debt"), Is.False);
    }

    [TestCase(" ", "a")]
    [TestCase("a", "a")]
    public void ParseSec_MalformedReviewPolicy_RejectsAmbiguousConfiguration(string first, string second)
    {
        var json = Source(Row("LongTermDebt", 100), Row("ShortTermBorrowings", 7));

        Assert.Throws<ArgumentException>(() => FundamentalSourceParser.ParseSec(json, "0000002969", Observed,
            "hash", Components, [first, second]));
    }

    [Test]
    public void ParseSec_ExplicitZeroTotalAndShortTerm_PreservesReportedZero()
    {
        var json = Source(Row("LongTermDebt", 0), Row("ShortTermBorrowings", 0));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", Components, ["a"]);

        Assert.That(facts.Single(fact => fact.Concept == "Debt").Value, Is.Zero);
    }

    [Test]
    public void ParseSec_AlternativeExplicitPolicy_DoesNotReplaceItsComponents()
    {
        var json = Source(Row("LongTermDebt", 100), Row("ShortTermBorrowings", 7), Row("LongTermDebtCurrent", 20));

        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", ["DebtCurrent", "ShortTermBorrowings"]);

        Assert.That(facts.Single(fact => fact.Concept == "Debt").Value, Is.EqualTo(27));
    }

    [Test]
    public void ParseSec_ConflictingReportedTotals_RejectsAmbiguousFiling()
    {
        var json = Source(Row("LongTermDebt", 100), Row("LongTermDebt", 101), Row("ShortTermBorrowings", 7));

        Assert.Throws<ArgumentException>(() => FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", Components));
    }

    [TestCase("2024-03-01T21:00:00Z", 0.535)]
    [TestCase("2024-06-29T21:00:00Z", null)]
    public void Build_ReportedDebtTotal_UsesNativeRatioAndUnchangedFreshness(string at, double? expected)
    {
        var json = Source(Row("LongTermDebt", 100), Row("ShortTermBorrowings", 7), Row("Assets", 200),
            Row("Revenues", 50, start: "2023-01-01"));
        var facts = FundamentalSourceParser.ParseSec(json, "0000002969", Observed, "hash", Components, ["a"]);

        var snapshot = new CorporateFeatureBuilder().Build("APD", "0000002969", DateTimeOffset.Parse(at),
            facts, FundamentalKnowledgeMode.HistoricalReconstruction, 180);

        snapshot.Validate();
        Assert.That(snapshot.Values[3], Is.EqualTo(expected));
        Assert.That(snapshot.Profile, Is.EqualTo("Corporate-Compact-v2"));
    }
}
