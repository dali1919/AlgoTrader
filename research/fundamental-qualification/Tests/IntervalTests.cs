using AlgoTrader.Fundamental.Features;
using FundamentalCoverage;
using NUnit.Framework;

namespace FundamentalCoverageTests;

public sealed class IntervalTests
{
    private static readonly DateTimeOffset Origin = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static FundamentalFactVersion Fact(string concept, DateTimeOffset available) => new("issuer", concept, "USD",
        concept == "Revenue" ? new DateOnly(2019, 1, 1) : null, new(2019, 12, 31), 100, available, available, "filing", "hash");

    [Test]
    public void Boundaries_EmptyFacts_CoversEveryDecision()
    {
        Assert.That(FundamentalCoverageIntervals.Boundaries([], [Origin, Origin.AddDays(1)]), Is.EqualTo(new[] { 0, 2 }));
    }

    [Test]
    public void Boundaries_PublicationExactlyAtDecision_AppliesOnlyToNextDecision()
    {
        Assert.That(FundamentalCoverageIntervals.Boundaries([Fact("Assets", Origin.AddDays(1))],
            [Origin, Origin.AddDays(1), Origin.AddDays(2)]), Is.EqualTo(new[] { 0, 2, 3 }));
    }

    [Test]
    public void Boundaries_StalenessAtUtcMidnight_ExpiresOnDay181()
    {
        var at = new DateTimeOffset(2020, 6, 28, 20, 0, 0, TimeSpan.Zero);

        Assert.That(FundamentalCoverageIntervals.Boundaries([Fact("Revenue", Origin)],
            [at, new DateTimeOffset(2020, 6, 29, 0, 0, 0, TimeSpan.Zero), at.AddDays(1)], 180), Is.EqualTo(new[] { 0, 1, 3 }));
    }

    [Test]
    public void Boundaries_RevenueOfAnotherIssuer_RejectsMixedScope()
    {
        Assert.Throws<ArgumentException>(() => FundamentalCoverageIntervals.Boundaries(
            [Fact("Revenue", Origin), Fact("Assets", Origin) with { Issuer = "other" }], [Origin.AddDays(1)]));
    }

    [Test]
    public void Boundaries_UnorderedOrDuplicatedDecisions_RejectsCompression()
    {
        Assert.Throws<ArgumentException>(() => FundamentalCoverageIntervals.Boundaries([], [Origin.AddDays(1), Origin]));
        Assert.Throws<ArgumentException>(() => FundamentalCoverageIntervals.Boundaries([], [Origin, Origin]));
    }

    [Test]
    public void Boundaries_NonRevenuePeriodEnd_DoesNotCreateArtificialAgeCut()
    {
        var at = new DateTimeOffset(2020, 6, 28, 20, 0, 0, TimeSpan.Zero);

        Assert.That(FundamentalCoverageIntervals.Boundaries([Fact("Assets", Origin)], [at, at.AddDays(1)]), Is.EqualTo(new[] { 0, 2 }));
    }
    [Test]
    public void Boundaries_InvalidAgeOrEmptySchedule_RejectsUndefinedCoverage()
    {
        Assert.Throws<ArgumentException>(() => FundamentalCoverageIntervals.Boundaries([], []));
        Assert.Throws<ArgumentException>(() => FundamentalCoverageIntervals.Boundaries([], [Origin], 0));
    }

    [Test]
    public void Boundaries_NonUtcDecision_RejectsAmbiguousAgeDate()
    {
        Assert.Throws<ArgumentException>(() => FundamentalCoverageIntervals.Boundaries([], [Origin.ToOffset(TimeSpan.FromHours(1))]));
    }
}
