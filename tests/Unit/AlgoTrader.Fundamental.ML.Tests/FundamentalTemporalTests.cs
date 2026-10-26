using AlgoTrader.Fundamental.Features;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class FundamentalTemporalTests
{
    private static readonly DateTimeOffset Decision = DateTimeOffset.Parse("2020-06-01T20:00:00Z");

    private static FundamentalFactVersion Fact(double value, DateTimeOffset published, DateTimeOffset observed)
        => new("issuer", "Revenue", "USD", new DateOnly(2020, 1, 1), new DateOnly(2020, 3, 31),
            value, published, observed, value.ToString(System.Globalization.CultureInfo.InvariantCulture), "raw-sha");

    [Test]
    public void Read_FutureAmendment_PreservesEligibleVersion()
    {
        var original = Fact(100, Decision.AddDays(-20), Decision.AddYears(6));
        var revised = Fact(120, Decision.AddDays(20), Decision.AddYears(6));

        var result = FundamentalAsOfReader.Read([original, revised], "issuer", Decision, FundamentalKnowledgeMode.HistoricalReconstruction);

        Assert.That(result.Single().Value, Is.EqualTo(100));
    }

    [Test]
    public void Read_LaterCapture_RejectsStrictHistoricalUse()
    {
        var original = Fact(100, Decision.AddDays(-20), Decision.AddYears(6));

        var result = FundamentalAsOfReader.Read([original], "issuer", Decision, FundamentalKnowledgeMode.StrictObservedAsOf);

        Assert.That(result, Is.Empty);
    }

    [Test]
    public void Read_ConflictingSameVersion_RejectsAmbiguousFacts()
    {
        var original = Fact(100, Decision.AddDays(-20), Decision.AddDays(-10));

        Assert.Throws<ArgumentException>(() => FundamentalAsOfReader.Read(
            [original, original with { Value = 120 }], "issuer", Decision, FundamentalKnowledgeMode.HistoricalReconstruction));
    }

    [Test]
    public void Read_PublicationAtDecision_ExcludesBoundary()
    {
        var original = Fact(100, Decision, Decision);

        Assert.That(FundamentalAsOfReader.Read([original], "issuer", Decision,
            FundamentalKnowledgeMode.HistoricalReconstruction), Is.Empty);
    }
}
