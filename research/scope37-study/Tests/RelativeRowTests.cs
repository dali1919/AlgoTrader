using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace ScopeStudy.Tests;

public sealed class RelativeRowTests
{
    private static PreparedRow Row() => new("A", "A-0", DateTimeOffset.Parse("2020-01-01T21:00:00Z"),
        new float[50], new double[9], "Corporate-Compact-v2", "snapshot", "source",
        DateTimeOffset.Parse("2020-04-01T20:00:00Z"), -.05, .05, .10, SecDebtResolver.Policy, new string('a', 64));

    [Test]
    public void ValidateRows_RelativeReturnMatchesBothLegs_Accepts()
    {
        Assert.DoesNotThrow(() => StudyTarget.ValidateRows(StudyTarget.Resolve("MediumRelativeSPY"), [Row()]));
    }

    [Test]
    public void ValidateRows_MissingBenchmarkLeg_Rejects()
    {
        Assert.Throws<ArgumentException>(() => StudyTarget.ValidateRows(StudyTarget.Resolve("MediumRelativeSPY"), [Row() with { BenchmarkReturn = null }]));
    }

    [Test]
    public void ValidateRows_AbsoluteReturnPretendingToBeExcess_Rejects()
    {
        Assert.Throws<ArgumentException>(() => StudyTarget.ValidateRows(StudyTarget.Resolve("MediumRelativeSPY"), [Row() with { ForwardReturn = .05 }]));
    }
}
