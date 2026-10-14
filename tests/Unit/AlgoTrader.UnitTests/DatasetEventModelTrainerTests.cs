using AlgoTrader.Domain;
using AlgoTrader.Prediction;

namespace AlgoTrader.UnitTests;

public sealed class DatasetEventModelTrainerTests
{
    private static readonly DateTimeOffset First = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Cutoff = First.AddDays(110);

    [Test]
    public void Train_LateLabelsAndMissingLabels_UsesOnlyMatureEvidenceAndPersistsExactManifest()
    {
        var snapshot = Snapshot();
        var late = snapshot.Labels[0] with { EventId = "late", OutcomeKnownAt = Cutoff.AddTicks(-1), AvailableAt = Cutoff.AddTicks(1) };
        var atBoundary = snapshot.Labels[0] with { EventId = "boundary", AsOf = First.AddDays(100), OutcomeKnownAt = Cutoff, AvailableAt = Cutoff.ToOffset(TimeSpan.FromHours(3)) };
        snapshot = snapshot with
        {
            Observations = [.. snapshot.Observations, new("late", First, First, [999.0]), new("boundary", First.AddDays(100), First.AddDays(100), [1.0]), new("unlabeled", First, First, [999.0])],
            Labels = [.. snapshot.Labels, late, atBoundary]
        };

        var model = DatasetEventModelTrainer.Train(snapshot, Cutoff, new(Epochs: 20, EmbargoDays: 0));
        var withoutLate = DatasetEventModelTrainer.Train(snapshot with
        {
            Observations = snapshot.Observations.Where(row => row.EventId != "late" && row.EventId != "unlabeled").ToArray(),
            Labels = snapshot.Labels.Where(row => row.EventId != "late").ToArray()
        }, Cutoff, new(Epochs: 20, EmbargoDays: 0));

        Assert.That(model.TrainSamples + model.ValidationSamples, Is.EqualTo(99));
        Assert.That(model.ValidationSamples, Is.EqualTo(21));
        Assert.That(model.Coefficients, Is.EqualTo(withoutLate.Coefficients));
        Assert.That(model.DatasetManifest!.DatasetVersionId, Is.EqualTo("dataset"));
        Assert.That(model.DatasetManifest.FeatureSchemaId, Is.EqualTo("schema"));
        Assert.That(model.DatasetManifest.InstrumentId, Is.EqualTo("instrument"));
        Assert.That(model.DatasetManifest.HorizonDays, Is.EqualTo(2));
        Assert.That(model.DatasetManifest.ContentHash, Is.Not.EqualTo(withoutLate.DatasetManifest!.ContentHash));
        Assert.That(model.TrainingDataHash, Is.Not.EqualTo(withoutLate.TrainingDataHash));
    }

    [Test]
    public void Train_SameSizedDifferentSchemas_ChangesHashWithoutReinterpretingPreviousModel()
    {
        var snapshot = Snapshot();

        var original = DatasetEventModelTrainer.Train(snapshot, Cutoff, new(Epochs: 20, EmbargoDays: 0));
        var changed = DatasetEventModelTrainer.Train(snapshot with { Id = "new", FeatureSchema = new("new-schema", ["different"], "Different meaning") },
            Cutoff, new(Epochs: 20, EmbargoDays: 0));
        var replay = DatasetEventModelTrainer.Train(snapshot with { Observations = snapshot.Observations.Reverse().ToArray(), Labels = snapshot.Labels.Reverse().ToArray() },
            Cutoff, new(Epochs: 20, EmbargoDays: 0));

        Assert.That(changed.TrainingDataHash, Is.Not.EqualTo(original.TrainingDataHash));
        Assert.That(original.TrainingDataHash, Is.EqualTo(replay.TrainingDataHash));
        Assert.That(original.DatasetManifest!.FeatureSchemaId, Is.EqualTo("schema"));
    }

    private static TrainingDatasetSnapshot Snapshot() => new("dataset", "catalog", "instrument", "policy",
        new("schema", ["z-score"], "Standardized return"), new("label", 2, "Two calendar days"),
        Enumerable.Range(0, 100).Select(index => new TrainingFeatureObservation(index.ToString(), First.AddDays(index), First.AddDays(index), [index % 2 == 0 ? 1.0 : -1.0])).ToArray(),
        Enumerable.Range(0, 100).Select(index => new TrainingOutcomeLabel(index.ToString(), First.AddDays(index), First.AddDays(index + 2), First.AddDays(index + 2), index % 2 == 0, 0.02)).ToArray());
}
