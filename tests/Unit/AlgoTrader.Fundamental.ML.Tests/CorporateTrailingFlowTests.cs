using AlgoTrader.Fundamental.Features;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

public sealed class CorporateTrailingFlowTests
{
    private static readonly DateTimeOffset Decision = new(2026, 10, 28, 20, 0, 0, TimeSpan.Zero);

    private static FundamentalFactVersion Fact(string concept, DateOnly? start, DateOnly end, double value, string version = "filing")
        => new("issuer", concept, "USD", start, end, value,
            new DateTimeOffset(end.AddDays(30).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
            new DateTimeOffset(2026, 11, 15, 0, 0, 0, TimeSpan.Zero), version, "hash");

    private static FundamentalFactVersion[] Facts()
        => [
            Fact("Revenue", new(2026, 1, 1), new(2026, 6, 30), 700),
            Fact("Revenue", new(2025, 1, 1), new(2025, 6, 30), 500),
            Fact("Assets", null, new(2026, 6, 30), 200),
            Fact("Assets", null, new(2025, 6, 30), 100),
            Fact("OperatingCashFlow", new(2025, 1, 1), new(2025, 12, 31), 100),
            Fact("OperatingCashFlow", new(2026, 1, 1), new(2026, 6, 30), 70),
            Fact("OperatingCashFlow", new(2025, 1, 1), new(2025, 6, 30), 50)
        ];

    private static FundamentalFeatureSnapshot Build(FundamentalFactVersion[] facts,
        FundamentalKnowledgeMode mode = FundamentalKnowledgeMode.HistoricalReconstruction)
        => new CorporateFeatureBuilder().Build("asset", "issuer", Decision, facts, mode, 180);

    [Test]
    public void Build_AnnualPlusComparableCumulativeFlows_ReconstructsTrailingCashFlow()
    {
        var snapshot = Build(Facts());

        Assert.That(snapshot.Values[2], Is.EqualTo(.8).Within(1e-12));
        Assert.That(snapshot.Dependencies.Count(fact => fact.Concept == "OperatingCashFlow"), Is.EqualTo(3));
        snapshot.Validate();
    }

    [Test]
    public void Build_NegativeCumulativeCashFlow_PreservesSignedArithmetic()
    {
        var facts = Facts().Select(fact => fact.Concept == "OperatingCashFlow" && fact.PeriodEnd == new DateOnly(2026, 6, 30)
            ? fact with { Value = -20 } : fact).ToArray();

        Assert.That(Build(facts).Values[2], Is.EqualTo(.2).Within(1e-12));
    }

    [Test]
    public void Build_AnnualGap_RefusesTrailingReconstruction()
    {
        var facts = Facts().Select(fact => fact.Concept == "OperatingCashFlow" && fact.PeriodEnd == new DateOnly(2025, 12, 31)
            ? fact with { PeriodEnd = new DateOnly(2025, 12, 30) } : fact).ToArray();

        Assert.That(Build(facts).Values[2], Is.Null);
    }

    [Test]
    public void Build_MissingComparableCumulative_RefusesMissingAsZero()
    {
        var facts = Facts().Where(fact => !(fact.Concept == "OperatingCashFlow" && fact.PeriodEnd == new DateOnly(2025, 6, 30))).ToArray();

        Assert.That(Build(facts).Values[2], Is.Null);
    }

    [Test]
    public void Build_IncompatibleComparativeDuration_RefusesMismatchedPeriods()
    {
        var facts = Facts().Select(fact => fact.Concept == "OperatingCashFlow" && fact.PeriodEnd == new DateOnly(2025, 6, 30)
            ? fact with { PeriodEnd = new DateOnly(2025, 6, 15) } : fact).ToArray();

        Assert.That(Build(facts).Values[2], Is.Null);
    }

    [Test]
    public void Build_TrailingArithmeticOverflow_RefusesNonfiniteResult()
    {
        var facts = Facts().Select(fact => fact.Concept == "OperatingCashFlow" && fact.PeriodEnd != new DateOnly(2025, 6, 30)
            ? fact with { Value = double.MaxValue } : fact).ToArray();

        Assert.That(Build(facts).Values[2], Is.Null);
    }

    [Test]
    public void Build_ComparablePublishedAtDecision_RefusesFutureInformation()
    {
        var facts = Facts().Select(fact => fact.Concept == "OperatingCashFlow" && fact.PeriodEnd == new DateOnly(2025, 6, 30)
            ? fact with { AvailableFrom = Decision } : fact).ToArray();

        Assert.That(Build(facts).Values[2], Is.Null);
    }

    [Test]
    public void Build_ActualCapturesLaterThanDecision_RefusesStrictHistoricalObservation()
    {
        Assert.That(Build(Facts(), FundamentalKnowledgeMode.StrictObservedAsOf).Values[2], Is.Null);
    }

    [Test]
    public void Build_ReportedTrailingAnnualExists_PreservesOriginalValueAndDependencies()
    {
        var facts = Facts().Append(Fact("OperatingCashFlow", new(2025, 7, 1), new(2026, 6, 30), 150)).ToArray();
        var snapshot = Build(facts);

        Assert.That(snapshot.Values[2], Is.EqualTo(1).Within(1e-12));
        Assert.That(snapshot.Dependencies.Count(fact => fact.Concept == "OperatingCashFlow"), Is.EqualTo(1));
    }

    [Test]
    public void Build_AmbiguousFiscalYearBridges_RefusesArbitraryChoice()
    {
        var facts = Facts().Concat(new[]
        {
            Fact("OperatingCashFlow", new(2025, 2, 1), new(2026, 1, 31), 110),
            Fact("OperatingCashFlow", new(2026, 2, 1), new(2026, 6, 30), 60),
            Fact("OperatingCashFlow", new(2025, 2, 1), new(2025, 6, 30), 40)
        }).ToArray();

        Assert.That(Build(facts).Values[2], Is.Null);
    }
}
