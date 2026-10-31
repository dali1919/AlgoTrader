using AlgoTrader.Technical.ML;
using NUnit.Framework;

namespace ScopeStudy.Tests;

public sealed class RelativeTargetTests
{
    [Test]
    public void Resolve_MediumRelativeSpy_BindsBenchmarkAndEqualCosts()
    {
        var target = StudyTarget.Resolve("MediumRelativeSPY");

        Assert.That(target.HorizonSessions, Is.EqualTo(63));
        Assert.That(target.TargetKind, Is.EqualTo("BenchmarkExcessReturn"));
        Assert.That(target.BenchmarkSymbol, Is.EqualTo("SPY"));
        Assert.That(target.RoundTripCostBps, Is.EqualTo(20));
        Assert.That(target.BenchmarkCostBps, Is.EqualTo(20));
        Assert.That(target.TargetId, Is.Not.EqualTo(StudyTarget.Resolve("Medium").TargetId));
    }

    [Test]
    public void Build_AssetRisesButLagsBenchmark_ProducesNegativeRelativeTarget()
    {
        var origin = new DateOnly(2020, 1, 1);
        TechnicalMlSeries Series(string symbol, double last) => new(symbol, "SplitAdjustedOHLCNoDividends",
            Enumerable.Range(0, 283).Select(index =>
            {
                var close = index == 282 ? last : 100;
                return new TechnicalMlBar(origin.AddDays(index), new DateTimeOffset(origin.AddDays(index).ToDateTime(new TimeOnly(21, 0)), TimeSpan.Zero), 100,
                    Math.Max(100, close), Math.Min(100, close), close, 1, false);
            }).ToArray(), "USD");
        var target = StudyTarget.Resolve("MediumRelativeSPY");

        var row = TechnicalMlDataset.Build(Series("A", 105), target.ReturnProtocol, Series("SPY", 110))[0];

        Assert.That(row.AssetNetReturn, Is.EqualTo(.0479).Within(1e-12));
        Assert.That(row.BenchmarkReturn, Is.EqualTo(.0978).Within(1e-12));
        Assert.That(row.ForwardReturn, Is.EqualTo(-.0499).Within(1e-12));
    }

    [Test]
    public void Resolve_AbsoluteLegacyTarget_PreservesIdentity()
    {
        Assert.That(StudyTarget.Resolve("Medium").TargetId, Is.EqualTo(TechnicalTrendProtocol.Defaults().Single(item => item.Name == "Medium").TargetId));
        Assert.Throws<InvalidOperationException>(() => StudyTarget.Resolve("Unknown"));
    }
}
