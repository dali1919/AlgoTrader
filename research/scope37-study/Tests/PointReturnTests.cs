using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace ScopeStudy.Tests;

public sealed class PointReturnTests
{
    private static PreparedRow Row() => new("A", "A-0", DateTimeOffset.Parse("2020-01-01T21:00:00Z"), new float[50],
        new double[9], "Corporate-Compact-v2", "snapshot", "source", DateTimeOffset.Parse("2020-04-01T20:00:00Z"), -.05, .05, .10, SecDebtResolver.Policy, new string('a', 64));

    [Test]
    public void RequireFitting_LabelAtCutoff_RejectsBoundaryLeak()
    {
        Assert.Throws<ArgumentException>(() => PointReturnAdapter.RequireFitting([Row()], Row().LabelEndAt!.Value));
    }

    [Test]
    public void RequireFitting_UnobservedOutcome_RejectsInferenceRows()
    {
        Assert.Throws<ArgumentException>(() => PointReturnAdapter.RequireFitting([Row() with { LabelEndAt = null, ForwardReturn = null }], DateTimeOffset.Parse("2021-01-01T00:00:00Z")));
    }

    [Test]
    public void RequireFitting_DuplicateDecision_RejectsInput()
    {
        Assert.Throws<ArgumentException>(() => PointReturnAdapter.RequireFitting([Row(), Row()], DateTimeOffset.Parse("2021-01-01T00:00:00Z")));
    }
}
