using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecRoundedDuplicateTests
{
    private static string Fact(string value, string accuracy) =>
        $"<g:ShortTermBorrowings contextRef='c' unitRef='usd' decimals='{accuracy}'>{value}</g:ShortTermBorrowings>";

    private static SecDebtResolution Resolve(params string[] facts)
    {
        var xml = DebtTestSource.Instance().Replace(Fact("100", "INF"), string.Concat(facts));
        return DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: xml));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Resolve_ConsistentRoundedDuplicates_SelectsReportedMostAccurateValue(bool reverse)
    {
        var facts = new[] { Fact("120", "-2"), Fact("100", "INF"), Fact("101", "-1") };
        Assert.That(Resolve(reverse ? facts.Reverse().ToArray() : facts).Debt, Is.EqualTo(1000));
    }

    [Test]
    public void Resolve_ClosedIntervalsTouch_SelectsMostAccurateReportedValue()
    {
        // [50,150] and [150,150] intersect at a closed endpoint.
        var amounts = DebtTestSource.Amounts();
        amounts["ShortTermBorrowings"] = 150;
        amounts["OtherLiabilitiesCurrent"] = 350;
        var xml = DebtTestSource.Instance(amounts).Replace(Fact("150", "INF"), Fact("100", "-2") + Fact("150", "INF"));
        Assert.That(DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(instance: xml)).Debt, Is.EqualTo(1050));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Resolve_SameAccuracyDifferentValues_RejectsEvenOverlappingIntervals(bool reverse)
    {
        var facts = new[] { Fact("100", "0"), Fact("101", "0"), Fact("100", "-2") };
        Assert.That(Resolve(reverse ? facts.Reverse().ToArray() : facts).Debt, Is.Null);
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void Resolve_DisjointCoarseIntervals_RejectsWholeGroup(int rotation)
    {
        var facts = new[] { Fact("100", "INF"), Fact("50", "-2"), Fact("160", "-2") };
        Assert.That(Resolve(facts.Skip(rotation).Concat(facts.Take(rotation)).ToArray()).Debt, Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Resolve_NilAmongRoundedDuplicates_RemainsConflicting(bool reverse)
    {
        var facts = new[] { Fact("100", "INF"), Fact("120", "-2"), "<g:ShortTermBorrowings contextRef='c' unitRef='usd' xsi:nil='true'/>" };
        Assert.That(Resolve(reverse ? facts.Reverse().ToArray() : facts).Debt, Is.Null);
    }
    [TestCase("100.0", "100", 0)]
    [TestCase("100", "100.0", 1)]
    public void Resolve_NumericallyIdenticalDuplicates_PreservesLastReportedDecimalRepresentation(string first, string last, int scale)
    {
        var result = Resolve(Fact(first, "INF"), Fact(last, "INF"));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That((decimal.GetBits(result.Debt!.Value)[3] >> 16) & 0xff, Is.EqualTo(scale));
    }

}
