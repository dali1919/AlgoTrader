using System.Text.Json;
using AlgoTrader.Domain;

namespace AlgoTrader.UnitTests;

public sealed class TrainingDatasetIntegrityTests
{
    private static readonly DateTimeOffset AsOf = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public void Canonicalize_ReorderedRowsAndUtcOffsets_PreservesFeatureOrderAndStablePayload()
    {
        var initial = Snapshot();
        var second = initial.Observations[0] with { EventId = "second", AsOf = AsOf.AddDays(1), AvailableAt = AsOf };
        var first = initial with { Observations = [second, initial.Observations[0]] };
        var reordered = first with { Observations = [initial.Observations[0] with { AsOf = AsOf.ToOffset(TimeSpan.FromHours(2)) }, second] };

        var canonical = TrainingDatasetIntegrity.Canonicalize(first);

        Assert.That(JsonSerializer.Serialize(canonical), Is.EqualTo(JsonSerializer.Serialize(TrainingDatasetIntegrity.Canonicalize(reordered))));
        Assert.That(canonical.FeatureSchema.FeatureNames, Is.EqualTo(new[] { "z-score", "abnormal-volume" }));
        Assert.That(canonical.Observations.Select(row => row.EventId), Is.EqualTo(new[] { "event", "second" }));
    }

    [TestCase("schema")]
    [TestCase("definition")]
    [TestCase("dimension")]
    [TestCase("lookahead")]
    [TestCase("duplicate")]
    [TestCase("orphan")]
    [TestCase("horizon")]
    [TestCase("label-availability")]
    [TestCase("nonfinite")]
    [TestCase("return")]
    [TestCase("identity")]
    public void Canonicalize_InvalidIntegrity_RejectsSnapshot(string defect)
    {
        var snapshot = Snapshot();
        var invalid = defect switch
        {
            "schema" => snapshot with { FeatureSchema = snapshot.FeatureSchema with { FeatureNames = ["x", "x"] } },
            "definition" => snapshot with { OutcomeDefinition = snapshot.OutcomeDefinition with { Definition = " " } },
            "dimension" => snapshot with { Observations = [snapshot.Observations[0] with { Values = [1.0] }] },
            "lookahead" => snapshot with { Observations = [snapshot.Observations[0] with { AvailableAt = AsOf.AddTicks(1) }] },
            "duplicate" => snapshot with { Observations = [snapshot.Observations[0], snapshot.Observations[0]] },
            "orphan" => snapshot with { Labels = [snapshot.Labels[0] with { EventId = "missing" }] },
            "horizon" => snapshot with { Labels = [snapshot.Labels[0] with { OutcomeKnownAt = AsOf }] },
            "label-availability" => snapshot with { Labels = [snapshot.Labels[0] with { AvailableAt = AsOf }] },
            "nonfinite" => snapshot with { Observations = [snapshot.Observations[0] with { Values = [double.NaN, 0.0] }] },
            "return" => snapshot with { Labels = [snapshot.Labels[0] with { ForwardReturn = double.PositiveInfinity }] },
            _ => snapshot with { InstrumentId = " " }
        };

        Assert.Throws<ArgumentException>(() => TrainingDatasetIntegrity.Canonicalize(invalid));
    }

    private static TrainingDatasetSnapshot Snapshot() => new("dataset", "catalog", "instrument", "policy",
        new("schema", ["z-score", "abnormal-volume"], "Values known at the observation timestamp"),
        new("label", 2, "Two calendar day abnormal return"),
        [new("event", AsOf, AsOf, [1.0, 2.0])],
        [new("event", AsOf, AsOf.AddDays(2), AsOf.AddDays(3), true, 0.02)]);
}
