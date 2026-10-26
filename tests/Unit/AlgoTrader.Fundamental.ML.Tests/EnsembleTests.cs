using AlgoTrader.Ensemble.ML;
using AlgoTrader.MachineLearning;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class EnsembleTests
{
    private static readonly DateTimeOffset Decision = DateTimeOffset.Parse("2021-01-04T21:00:00Z");

    private static MulticlassEngineSignal Signal(string engine, double[] probabilities)
        => new(engine, engine + "-model", "asset", "target", 63, "USD", ["Bearish", "Stable", "Bullish"],
            Decision, Decision.AddDays(-1), probabilities);

    [Test]
    public void Combine_CompatibleSignals_ProducesWeightedDistribution()
    {
        var technical = Signal("Technical", [0.2, 0.3, 0.5]);
        var fundamental = Signal("Fundamental", [0.4, 0.4, 0.2]);

        var result = ProbabilityEnsemble.Combine(technical, fundamental, 0.5);

        Assert.That(result.Probabilities, Is.EqualTo(new[] { 0.3, 0.35, 0.35 }).Within(1e-12));
        Assert.That(result.Mode, Is.EqualTo("BothModels"));
    }

    [Test]
    public void Combine_MissingFundamental_ServesExplicitTechnicalFallback()
    {
        var technical = Signal("Technical", [0.2, 0.3, 0.5]);

        var result = ProbabilityEnsemble.Combine(technical, null, 0.5);

        Assert.That(result.Mode, Is.EqualTo("TechnicalOnlyFallback"));
        Assert.That(result.Probabilities, Is.EqualTo(technical.Probabilities));
    }

    [Test]
    public void Combine_IncompatibleTarget_RejectsCombination()
    {
        var technical = Signal("Technical", [0.2, 0.3, 0.5]);
        var fundamental = Signal("Fundamental", [0.4, 0.4, 0.2]) with { TargetId = "other" };

        Assert.Throws<ArgumentException>(() => ProbabilityEnsemble.Combine(technical, fundamental, 0.5));
    }

    [Test]
    public void Combine_InSampleSignal_RejectsCombination()
    {
        var technical = Signal("Technical", [0.2, 0.3, 0.5]) with { KnowledgeThrough = Decision };

        Assert.Throws<ArgumentException>(() => ProbabilityEnsemble.Combine(technical, null, 0.5));
    }
}
