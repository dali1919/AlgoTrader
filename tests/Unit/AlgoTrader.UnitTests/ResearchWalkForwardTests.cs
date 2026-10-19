using AlgoTrader.Domain;

namespace AlgoTrader.UnitTests;

public sealed class ResearchWalkForwardTests
{
    private static readonly DateTimeOffset Start = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void Select_OverlappingAndLateLabels_PurgesWithExplicitPreTestEmbargo()
    {
        var dataset = Dataset();

        var fold = ResearchWalkForward.Select(dataset, Start, Start.AddDays(6), Start.AddDays(9), TimeSpan.FromDays(2));

        Assert.That(fold.Training.Select(row => row.EventId), Is.EqualTo(new[] { "e1", "e2", "e3" }));
        Assert.That(fold.Test.Select(row => row.EventId), Is.EqualTo(new[] { "e6", "e7", "e8" }));
    }

    [Test]
    public void Select_LabelKnownAtTestBoundaryOrMissing_ExcludesFromTraining()
    {
        var dataset = Dataset();
        dataset = dataset with { Labels = dataset.Labels.Where(row => row.EventId != "e1")
            .Select(row => row.EventId == "e2" ? row with { AvailableAt = Start.AddDays(6) } : row).ToArray() };

        var fold = ResearchWalkForward.Select(dataset, Start, Start.AddDays(6), Start.AddDays(9), TimeSpan.Zero);

        Assert.That(fold.Training.Select(row => row.EventId), Is.EqualTo(new[] { "e3" }));
        Assert.That(fold.Test, Has.Length.EqualTo(3));
    }

    [Test]
    public void Select_ReorderedRowsAndRepeatedEventName_PreservesDatedIdentity()
    {
        var dataset = Dataset();
        dataset = dataset with { Observations = dataset.Observations.Reverse().Select(row => row with { EventId = "same" }).ToArray(),
            Labels = dataset.Labels.Reverse().Select(row => row with { EventId = "same" }).ToArray() };

        var fold = ResearchWalkForward.Select(dataset, Start.AddDays(1), Start.AddDays(6), Start.AddDays(9), TimeSpan.Zero);

        Assert.That(fold.Training.Select(row => row.AsOf), Is.EqualTo(new[] { Start.AddDays(1), Start.AddDays(2), Start.AddDays(3) }));
    }

    [TestCase(-1, 6, 9, 0)]
    [TestCase(6, 6, 9, 0)]
    [TestCase(0, 6, 6, 0)]
    [TestCase(0, 6, 9, -1)]
    [TestCase(0, 6, 9, 7)]
    public void Select_InvalidWindow_Rejects(int begin, int test, int end, int embargo)
    {
        var trainingStart = begin < 0 ? DateTimeOffset.MinValue : Start.AddDays(begin);
        var testStart = begin < 0 ? DateTimeOffset.MinValue.AddTicks(1) : Start.AddDays(test);
        var gap = begin < 0 ? TimeSpan.FromDays(1) : TimeSpan.FromDays(embargo);

        Assert.Throws<ArgumentException>(() => ResearchWalkForward.Select(Dataset(), trainingStart, testStart, Start.AddDays(end), gap));
    }

    [Test]
    public void Select_EmptyTrainingOrTest_RejectsUnusableFold()
    {
        var dataset = Dataset();

        Assert.Throws<ArgumentException>(() => ResearchWalkForward.Select(dataset, Start, Start.AddDays(1), Start.AddDays(2), TimeSpan.Zero));
        Assert.Throws<ArgumentException>(() => ResearchWalkForward.Select(dataset, Start, Start.AddDays(20), Start.AddDays(21), TimeSpan.Zero));
    }

    [Test]
    public void Select_FutureFeature_RejectsInsteadOfSilentlyUsingIt()
    {
        var dataset = Dataset();
        dataset = dataset with { Observations = [dataset.Observations[0] with { AvailableAt = Start.AddDays(1) }] };

        Assert.Throws<ArgumentException>(() => ResearchWalkForward.Select(dataset, Start, Start.AddDays(6), Start.AddDays(9), TimeSpan.Zero));
    }

    private static TrainingDatasetSnapshot Dataset() => new("dataset", "catalog", "instrument", "research",
        new("features", ["return"], "Prior return"), new("outcome", 2, "Two calendar days"),
        Enumerable.Range(0, 10).Select(day => new TrainingFeatureObservation("e" + day, Start.AddDays(day), Start.AddDays(day), [day])).ToArray(),
        Enumerable.Range(0, 10).Select(day => new TrainingOutcomeLabel("e" + day, Start.AddDays(day), Start.AddDays(day + 2),
            Start.AddDays(day == 0 ? 7 : day + 2), true, 0.01)).ToArray());
}
