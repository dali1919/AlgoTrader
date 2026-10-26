using AlgoTrader.Ensemble.ML;
using AlgoTrader.MachineLearning;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class EnsembleSelectionTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2020-01-01T00:00:00Z");

    private static EnsembleValidationRow Row(int index)
    {
        var decision = Start.AddDays(index);
        var label = index % 2;
        var technical = new MulticlassEngineSignal("Technical", "technical", "asset", "target", 5, "USD",
            ["Down", "Up"], decision, Start.AddDays(-10), [0.5, 0.5]);
        var fundamental = technical with { Engine = "Fundamental", ModelId = "fundamental",
            Probabilities = label == 0 ? [0.8, 0.2] : [0.2, 0.8] };
        return new(technical, fundamental, decision.AddDays(5), label);
    }

    [Test]
    public void Select_MatureValidationOnly_SelectsBetterFundamental()
    {
        var rows = Enumerable.Range(0, 80).Select(Row).ToArray();

        var selected = EnsembleWeightSelection.Select(rows, [0, 0.25, 0.5, 0.75, 1], Start.AddDays(90), 60, 40);

        Assert.That(selected.TechnicalWeight, Is.Zero);
        Assert.That(selected.SelectionKnowledgeThrough, Is.EqualTo(Start.AddDays(84)));
    }

    [Test]
    public void Select_ImmatureLabel_RejectsTestLeakage()
    {
        var rows = Enumerable.Range(0, 80).Select(Row).ToArray();
        rows[^1] = rows[^1] with { LabelAvailableAt = Start.AddDays(90) };

        Assert.Throws<ArgumentException>(() => EnsembleWeightSelection.Select(rows, [0, 0.5, 1], Start.AddDays(90), 60, 40));
    }

    [Test]
    public void Select_IdenticalEngines_PrefersTechnicalOnTie()
    {
        var rows = Enumerable.Range(0, 80).Select(Row).Select(row => row with
        {
            Fundamental = row.Fundamental with { Probabilities = row.Technical.Probabilities.ToArray() }
        }).ToArray();

        Assert.That(EnsembleWeightSelection.Select(rows, [0, 0.5, 1], Start.AddDays(90), 60, 40).TechnicalWeight, Is.EqualTo(1));
    }
}
