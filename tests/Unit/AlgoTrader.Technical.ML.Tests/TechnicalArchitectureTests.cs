using AlgoTrader.MachineLearning;
using AlgoTrader.Technical.ML;
using NUnit.Framework;

namespace AlgoTrader.Technical.ML.Tests;

public sealed class TechnicalArchitectureTests
{
    [Test]
    public void Features_FiftyUnweightedInputs_PreservePrefixAndMissingVolume()
    {
        var bars = Bars(400);

        var frames = TechnicalFeatureBuilder.Build(new("A", "SplitAdjustedOHLCNoDividends", bars));

        Assert.That(TechnicalFeatureBuilder.FeatureNames, Has.Count.EqualTo(50));
        Assert.That(frames.All(row => row.Features.Length == 50 && row.Features.All(float.IsFinite)), Is.True);
        Assert.That(frames.All(row => row.Features[48] == 0 && row.Features.Skip(44).Take(4).All(value => value == 0)), Is.True);
        var revised = TechnicalFeatureBuilder.Build(new("A", "SplitAdjustedOHLCNoDividends",
            bars.Select((bar, i) => i > 250 ? bar with { Close = bar.Close * 2, Open = bar.Open * 2, High = bar.High * 2, Low = bar.Low * 2 } : bar).ToArray()));
        Assert.That(revised.Where(row => row.AsOf <= bars[250].AvailableAt), Is.EqualTo(frames.Where(row => row.AsOf <= bars[250].AvailableAt)).Using<TechnicalFeatureFrame>((a, b) => a.SourceSha256 == b.SourceSha256 && a.Features.SequenceEqual(b.Features)));
    }

    [Test]
    public void Features_QualifiedVolumeAndRescaling_ComputeRatiosWithoutPriceLevel()
    {
        var bars = Bars(300).Select((bar, i) => bar with { Volume = i > 270 ? 2000 : 1000, VolumeQualified = true }).ToArray();

        var row = TechnicalFeatureBuilder.Build(new("A", "SplitAdjustedOHLCNoDividends", bars))[^1];
        var scaled = TechnicalFeatureBuilder.Build(new("A", "SplitAdjustedOHLCNoDividends", bars.Select(bar => bar with
        { Open = bar.Open * 5, High = bar.High * 5, Low = bar.Low * 5, Close = bar.Close * 5 }).ToArray()))[^1];

        Assert.That(row.Features[48], Is.EqualTo(1));
        Assert.That(row.Features[44], Is.EqualTo(1));
        Assert.That(scaled.Features, Is.EqualTo(row.Features).Within(1e-5));
        var explanation = TechnicalMarketContext.Describe(row);
        Assert.That(explanation.Kind, Is.EqualTo("DescriptiveContextNotModelAttribution"));
        Assert.That(explanation.Volume, Is.Not.Null);
    }

    [Test]
    public void Dataset_RelativeBenchmark_UsesSameEntryAndExitSessions()
    {
        var asset = Bars(310);
        var benchmark = Bars(310);
        asset[220] = asset[220] with { Open = 100, Low = 99 };
        asset[282] = asset[282] with { Close = 115, High = 250, Low = 99 };
        benchmark[220] = benchmark[220] with { Open = 100, Low = 99 };
        benchmark[282] = benchmark[282] with { Close = 105, High = 250, Low = 99 };
        var protocol = new TechnicalMlProtocol(TargetReturn: 0, RoundTripCostBps: 0,
            TargetKind: "BenchmarkExcessReturn", BenchmarkSymbol: "B");

        var row = TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", asset), protocol,
            new("B", "SplitAdjustedOHLCNoDividends", benchmark))[0];

        Assert.That(row.ForwardReturn, Is.EqualTo(.1).Within(1e-12));
        Assert.That(row.Label, Is.True);
        Assert.That(row.BenchmarkReturn, Is.EqualTo(.05).Within(1e-12));
        Assert.Throws<ArgumentException>(() => TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", asset), protocol));
        var missing = benchmark.Where((_, i) => i != 282).ToArray();
        Assert.That(TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", asset), protocol,
            new("B", "SplitAdjustedOHLCNoDividends", missing))[0].Label, Is.Null);
    }

    [Test]
    public void Dataset_FiveSessionDirection_KeepsSeparateTargetIdentity()
    {
        var protocol = new TechnicalMlProtocol(HorizonSessions: 5, TargetReturn: 0, RoundTripCostBps: 0);

        var rows = TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", Bars(300)), protocol);

        Assert.That(rows.TakeLast(5).All(row => row.Label is null), Is.True);
        Assert.That(protocol.TargetId, Is.Not.EqualTo(new TechnicalMlProtocol().TargetId));
        Assert.That(TechnicalMarketContext.Describe(TechnicalFeatureBuilder.Build(new("A", "SplitAdjustedOHLCNoDividends", Bars(300)))[0]).Volume, Is.Null);
    }

    [Test]
    public void MetaInputs_InSampleOrMismatchedHorizon_RejectsLeakage()
    {
        var signals = new[] { new MlEngineSignal("technical", "target", 63, "USD", At(10), At(9), .6, "OutOfSample", "model-1") };

        Assert.That(MlMetaFeatures.Assemble(signals, ["technical"], "target", 63, "USD", At(10)), Is.EqualTo(new[] { .6f }));
        Assert.Throws<ArgumentException>(() => MlMetaFeatures.Assemble(signals, ["technical", "macro"], "target", 63, "USD", At(10)));
        Assert.Throws<ArgumentException>(() => MlMetaFeatures.Assemble([signals[0] with { Origin = "InSample" }], ["technical"], "target", 63, "USD", At(10)));
        Assert.Throws<ArgumentException>(() => MlMetaFeatures.Assemble(signals, ["technical"], "target", 5, "USD", At(10)));
    }

    internal static TechnicalMlBar[] Bars(int count) => Enumerable.Range(0, count).Select(i =>
    {
        var value = 150 * Math.Exp(.0002 * i + .15 * Math.Sin(i * .04));
        return new TechnicalMlBar(DateOnly.FromDateTime(At(i).Date), At(i), value, value * 1.02, value * .98, value);
    }).ToArray();

    internal static DateTimeOffset At(int day) => new DateTimeOffset(2020, 1, 1, 22, 0, 0, TimeSpan.Zero).AddDays(day);
}
