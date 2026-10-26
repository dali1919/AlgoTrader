using AlgoTrader.Ensemble.ML;
using AlgoTrader.MachineLearning;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class LearnedOofHistoryTests
{
    [Test]
    public void Merge_OverlappingFolds_UsesLatestEligibleProducerWithoutDuplicateDates()
    {
        var date = DateTimeOffset.Parse("2020-01-01T21:00:00Z");
        var signal = new MulticlassEngineSignal("Technical", "old", "asset", "target", 5, "USD", ["Down", "Up"],
            date, date.AddDays(-10), [0.3, 0.7]);
        var old = new EnsembleValidationRow(signal, signal with { Engine = "Fundamental" }, date.AddDays(5), 1);
        var recent = old with { Technical = signal with { ModelId = "recent", KnowledgeThrough = date.AddDays(-1) } };

        var rows = LearnedOofHistory.Merge([old], [recent], date.AddDays(10), ["asset"]);

        Assert.That(rows.Length, Is.EqualTo(1));
        Assert.That(rows[0].Technical.ModelId, Is.EqualTo("recent"));
    }

    [Test]
    public void Merge_ConflictingLabel_RejectsAmbiguousHistory()
    {
        var date = DateTimeOffset.Parse("2020-01-01T21:00:00Z");
        var signal = new MulticlassEngineSignal("Technical", "old", "asset", "target", 5, "USD", ["Down", "Up"],
            date, date.AddDays(-10), [0.3, 0.7]);
        var row = new EnsembleValidationRow(signal, signal with { Engine = "Fundamental" }, date.AddDays(5), 1);

        Assert.Throws<ArgumentException>(() => LearnedOofHistory.Merge([row], [row with { Class = 0 }], date.AddDays(10), ["asset"]));
    }
}
