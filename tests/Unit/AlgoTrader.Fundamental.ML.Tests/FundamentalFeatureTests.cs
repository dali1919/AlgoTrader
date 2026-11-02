using AlgoTrader.Fundamental.Features;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class FundamentalFeatureTests
{
    [Test]
    public void Build_TwelveAndSixteenWeekFiscalQuarters_UsesContinuousAnnualCover()
    {
        var ends = new[] { new DateOnly(2021, 9, 4), new DateOnly(2021, 12, 25), new DateOnly(2022, 3, 19), new DateOnly(2022, 6, 11) };
        var starts = new[] { new DateOnly(2021, 6, 13), new DateOnly(2021, 9, 5), new DateOnly(2021, 12, 26), new DateOnly(2022, 3, 20) };
        var facts = ends.Select((end, index) => Fact("Revenue", starts[index], end, 25) with { AvailableFrom = Decision.AddMonths(4), FirstObservedAt = Decision.AddMonths(4) }).ToArray();

        var result = new CorporateFeatureBuilder().Build("asset", "issuer", Decision.AddMonths(5), facts,
            FundamentalKnowledgeMode.HistoricalReconstruction);
        var cumulative = new[] { Fact("OperatingCashFlow", new(2021, 1, 1), new(2021, 9, 4), 30),
            Fact("OperatingCashFlow", new(2021, 1, 1), new(2021, 12, 25), 50) };

        Assert.That(CorporateFlowNormalizer.Normalize(cumulative).Any(row => row.PeriodStart == new DateOnly(2021, 9, 5) && row.Value == 20), Is.True);
        Assert.That(result.Dependencies.Where(fact => fact.Concept == "Revenue").Count(), Is.EqualTo(4));
    }

    private static readonly DateTimeOffset Decision = DateTimeOffset.Parse("2022-03-01T21:00:00Z");

    private static FundamentalFactVersion Fact(string concept, DateOnly? start, DateOnly end, double value)
        => new("issuer", concept, "USD", start, end, value, Decision.AddDays(-20), Decision.AddDays(-10),
            concept + start + end, "hash");

    [Test]
    public void Build_AnnualAccounts_ComputesKnownCompactRatios()
    {
        var facts = new List<FundamentalFactVersion>();
        for (var year = 2020; year <= 2021; year++)
        {
            var start = new DateOnly(year, 1, 1);
            var end = new DateOnly(year, 12, 31);
            facts.AddRange([Fact("Revenue", start, end, year == 2020 ? 100 : 120),
                Fact("OperatingIncome", start, end, year == 2020 ? 10 : 24),
                Fact("OperatingCashFlow", start, end, 30), Fact("NetIncome", start, end, 20),
                Fact("Assets", null, end, 200) with { Version = "Debt" + end }, Fact("Debt", null, end, 50),
                Fact("Debt", null, end, 1) with { Concept = FundamentalFeatureSnapshot.DebtQualificationConcept, Unit = "binary" }]);
        }

        var result = new CorporateFeatureBuilder().Build("asset", "issuer", Decision, facts.ToArray(), FundamentalKnowledgeMode.HistoricalReconstruction);

        Assert.That(result.Values.Take(6), Is.EqualTo(new double?[] { 0.2, 0.2, 0.15, 0.25, -0.05, 0.1 }).Within(1e-10));
        Assert.That(result.FeatureNames, Does.Contain("NetMargin"));
        Assert.That(result.Values[6], Is.EqualTo(20.0 / 120).Within(1e-10));
        Assert.DoesNotThrow(result.Validate);
    }

    [Test]
    public void Normalize_CumulativeCashFlows_DerivesQ2Q3Q4WithoutOverlap()
    {
        var start = new DateOnly(2021, 1, 1);
        var rows = new[] { Fact("OperatingCashFlow", start, new(2021, 3, 31), 10),
            Fact("OperatingCashFlow", start, new(2021, 6, 30), 25),
            Fact("OperatingCashFlow", start, new(2021, 9, 30), 45),
            Fact("OperatingCashFlow", start, new(2021, 12, 31), 70) };

        var normalized = CorporateFlowNormalizer.Normalize(rows);

        Assert.That(normalized.Single(row => row.PeriodStart == new DateOnly(2021, 4, 1)).Value, Is.EqualTo(15));
        Assert.That(normalized.Single(row => row.PeriodStart == new DateOnly(2021, 7, 1)).Value, Is.EqualTo(20));
        Assert.That(normalized.Single(row => row.PeriodStart == new DateOnly(2021, 10, 1)).Value, Is.EqualTo(25));
    }

    [Test]
    public void Build_ExpiredReports_LeavesExplicitMissingValues()
    {
        var rows = new[] { Fact("Revenue", new(2019, 1, 1), new(2019, 12, 31), 100) };

        var result = new CorporateFeatureBuilder().Build("asset", "issuer", Decision, rows, FundamentalKnowledgeMode.HistoricalReconstruction);

        Assert.That(result.Values.All(value => value is null), Is.True);
    }

    [Test]
    public void Build_MacroFutureRevision_PreservesEarlierSnapshot()
    {
        var rows = new List<FundamentalFactVersion>();
        foreach (var series in new[] { "FEDFUNDS", "CPIAUCSL", "UNRATE" })
        {
            foreach (var months in new[] { 0, 3, 12, 15 })
            {
                rows.Add(new("US-MACRO", series, "level", null, new DateOnly(2022, 1, 1).AddMonths(-months),
                    100 + 15 - months, Decision.AddDays(-20), Decision.AddDays(-10), series + months, "hash"));
            }
        }
        var builder = new MacroFeatureBuilder();
        var first = builder.Build("SPY", Decision, rows.ToArray(), FundamentalKnowledgeMode.HistoricalReconstruction);
        rows.Add(rows[0] with { Value = 999, AvailableFrom = Decision.AddDays(1), Version = "future" });

        var second = builder.Build("SPY", Decision, rows.ToArray(), FundamentalKnowledgeMode.HistoricalReconstruction);

        Assert.That(second.Id, Is.EqualTo(first.Id));
        Assert.That(first.Values.All(value => value.HasValue), Is.True);
    }
}
