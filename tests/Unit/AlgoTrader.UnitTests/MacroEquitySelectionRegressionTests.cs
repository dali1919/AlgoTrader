using AlgoTrader.Domain;
using AlgoTrader.Equity;
using AlgoTrader.Macro;
namespace AlgoTrader.UnitTests;
public sealed class MacroEquitySelectionRegressionTests
{
    [Test]
    public void Compute_AnnualAndNewQuarterlyFiling_PreservesAdmissibleAnnualMethod()
    {
        var at = new DateTimeOffset(2024, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var start = new DateOnly(2023, 1, 1);
        var end = new DateOnly(2023, 12, 31);
        var income = new CorporateFact("us-gaap", "NetIncomeLoss", 20, "USD", start, end, new(2024, 2, 1), "annual", 2023, "FY", "/income");
        var revenue = income with { Name = "Revenues", Value = 100, EvidencePath = "/revenue" };
        var annual = new CorporateReportSource("annual", "sec:0000000001", "annual", "10-K", at.AddMonths(-4), at.AddMonths(-4), "text", "complete", "capture", [income, revenue]);
        var quarter = annual with { Id = "quarter", Accession = "quarter", Form = "10-Q", PublishedAtUtc = at.AddMonths(-1),
            Facts = [income with { EndDate = new(2024, 3, 31), StartDate = new(2024, 1, 1), Accession = "quarter" }] };
        var context = new AnalysisContext("mixed-filings", at, 1, "months", "HistoricalReconstruction", "native-source-v1", [annual.IssuerId], [], "test", new string('A', 64));

        var result = DeterministicEquityAgent.Compute(context, [annual, quarter]);

        Assert.That(result.Metrics.Single(x => x.Name == "net_margin").Value, Is.EqualTo(20));
        Assert.That(result.Evidence!.Single(x => x.Metric == "net_margin").FilingVersionId, Is.EqualTo("annual"));
    }
    [Test]
    public void Compute_ConflictingVintageAtSamePublication_ReportsAmbiguityRatherThanInventingTieBreak()
    {
        var at = new DateTimeOffset(2024, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var row = new NativeMacroVintage("a", "FEDFUNDS", new(2024, 1, 1), 5, at.AddDays(-1), "ALFRED-vintage", at);
        var context = new AnalysisContext("ambiguous", at, 1, "months", "HistoricalReconstruction", "native-source-v1", ["FEDFUNDS"], [], "test", new string('A', 64));

        var result = DeterministicMacroAgent.Compute(context, [row, row with { VersionId = "b", Value = 99 }]);

        Assert.That(result.Metrics.Single(x => x.Name == "FEDFUNDS.level").Value, Is.Null);
        Assert.That(result.Warnings, Does.Contain("FEDFUNDS: conflicting values at the same vintage availability"));
    }
    [TestCase(false)]
    [TestCase(true)]
    public void Compute_OldFiscalAmendmentWithRecentCoverInstant_DoesNotReplaceLatestAnnualPeriod(bool missingLatestFacts)
    {
        var at = new DateTimeOffset(2025, 4, 1, 0, 0, 0, TimeSpan.Zero);
        CorporateFact Fact(string accession, int year, string name, decimal? value) => new("us-gaap", name,
            value, "USD", new DateOnly(year, 1, 1), new(year, 12, 31), accession == "old" ? new(2025, 3, 31) : new(2025, 2, 1), accession,
            year, "FY", "/" + accession + "/" + name);
        var latest = new CorporateReportSource("latest", "sec:0000000001", "latest", "10-K", at.AddMonths(-2),
            at.AddMonths(-2), "text-latest", "complete", "capture-latest",
            [Fact("latest", 2024, "Revenues", 100), Fact("latest", 2024, "NetIncomeLoss", 30)]);
        var amendment = latest with { Id = "old-amendment", Accession = "old", Form = "10-K/A", PublishedAtUtc = at.AddDays(-1), RecordedAtUtc = at.AddDays(-1),
            Facts = [Fact("old", 2022, "Revenues", 100), Fact("old", 2022, "NetIncomeLoss", 20),
                new("us-gaap", "CommonStockSharesOutstanding", 10, "shares", null, new(2025, 3, 15), new(2025, 3, 31), "old", 2022, "FY", "/cover-shares")] };
        var context = new AnalysisContext("fiscal-ranking", at, 1, "months", "HistoricalReconstruction", "native-source-v1", [latest.IssuerId], [], "test", new string('A', 64));

        if (missingLatestFacts)
        {
            latest = latest with { Facts = [Fact("latest", 2023, "Revenues", 100), Fact("latest", 2023, "NetIncomeLoss", 20),
                Fact("latest", 2024, "Revenues", null), Fact("latest", 2024, "NetIncomeLoss", null)] };
            var missing = DeterministicEquityAgent.Compute(context, [latest]);

            Assert.That(missing.Metrics.Single(x => x.Name == "net_margin").Value, Is.Null,
                "Missing current fiscal facts must not silently fall back to an earlier comparative fiscal period.");
            return;
        }

        var result = DeterministicEquityAgent.Compute(context, [latest, amendment]);

        Assert.That(result.Metrics.Single(x => x.Name == "net_margin").Value, Is.EqualTo(30));
        Assert.That(result.Evidence!.Single(x => x.Metric == "net_margin").FilingVersionId, Is.EqualTo("latest"));
    }

}
