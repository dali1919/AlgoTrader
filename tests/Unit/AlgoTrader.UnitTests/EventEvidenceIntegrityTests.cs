using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Prediction;

namespace AlgoTrader.UnitTests;

public sealed class EventEvidenceIntegrityTests
{
    private static readonly DateTimeOffset First = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly string Hash = new('A', 64);

    [Test]
    public void Canonicalize_OffsetsAndReorderedEvidence_ProducesStableFrozenValidation()
    {
        var first = Validation() with { Evidence = [Evidence("second"), Evidence("article")] };
        var reordered = first with { ReviewedAt = first.ReviewedAt.ToOffset(TimeSpan.FromHours(2)), Evidence = first.Evidence.Reverse().ToArray() };

        var canonical = EventEvidenceIntegrity.Canonicalize(first);

        Assert.That(JsonSerializer.Serialize(canonical), Is.EqualTo(JsonSerializer.Serialize(EventEvidenceIntegrity.Canonicalize(reordered))));
        Assert.That(canonical.Evidence.Select(item => item.DocumentVersionId), Is.EqualTo(new[] { "article", "second" }));
    }

    [TestCase("future-review")]
    [TestCase("future-evidence")]
    [TestCase("hash")]
    [TestCase("duplicate")]
    [TestCase("reviewer")]
    public void Canonicalize_InvalidFrozenValidation_RejectsEvidence(string defect)
    {
        var valid = Validation();
        var invalid = defect switch
        {
            "future-review" => valid with { RecordedAt = First },
            "future-evidence" => valid with { Evidence = [Evidence("article") with { AvailableAt = valid.ReviewedAt.AddTicks(1) }] },
            "hash" => valid with { Evidence = [Evidence("article") with { ContentHash = "invalid" }] },
            "duplicate" => valid with { Evidence = [Evidence("article"), Evidence("article")] },
            _ => valid with { Reviewer = " " }
        };

        Assert.Throws<ArgumentException>(() => EventEvidenceIntegrity.Canonicalize(invalid));
    }

    [TestCase("missing-feature")]
    [TestCase("missing-label")]
    [TestCase("future-feature")]
    [TestCase("future-validation")]
    [TestCase("wrong-event")]
    [TestCase("wrong-category")]
    [TestCase("wrong-outcome")]
    [TestCase("wrong-document")]
    public void Canonicalize_StrictDatasetInvalidLineage_RejectsSnapshot(string defect)
    {
        var dataset = Dataset();
        var links = dataset.EvidenceLinks!;
        var invalid = defect switch
        {
            "missing-feature" => dataset with { EvidenceLinks = [links[1]] },
            "missing-label" => dataset with { EvidenceLinks = [links[0]] },
            "future-feature" => dataset with { EvidenceLinks = [links[0] with { Validation = Validation() with { Evidence = [Evidence("article") with { AvailableAt = First.AddDays(1) }] } }, links[1]] },
            "future-validation" => dataset with { EvidenceLinks = links.Select(link => link with { Validation = Validation() with { RecordedAt = First.AddDays(3) } }).ToArray() },
            "wrong-event" => dataset with { EvidenceLinks = [links[0] with { EventId = "other" }, links[1]] },
            "wrong-category" => dataset with { EvidenceLinks = [links[0], links[1] with { Validation = Validation() with { Category = "other" } }] },
            "wrong-outcome" => dataset with { EvidenceLinks = links.Select(link => link with { Validation = Validation() with { Occurred = false } }).ToArray() },
            _ => dataset with { EvidenceLinks = [links[0] with { DocumentVersionId = "missing" }, links[1]] }
        };

        Assert.Throws<ArgumentException>(() => TrainingDatasetIntegrity.Canonicalize(invalid));
    }

    [Test]
    public void Train_StrictEvidenceManifests_AreStableAndChangeWhenValidationChanges()
    {
        var sample = Dataset();
        var observations = Enumerable.Range(0, 100).Select(index => sample.Observations[0] with
        {
            EventId = index.ToString(), AsOf = First.AddDays(index), AvailableAt = First.AddDays(index)
        }).ToArray();
        var labels = observations.Select(row => sample.Labels[0] with
        {
            EventId = row.EventId, AsOf = row.AsOf, OutcomeKnownAt = row.AsOf.AddDays(2), AvailableAt = row.AsOf.AddDays(2)
        }).ToArray();
        var links = observations.SelectMany(row =>
        {
            var validation = Validation() with { Id = "v-" + row.EventId, EventId = row.EventId, ReviewedAt = row.AsOf.AddDays(2), RecordedAt = row.AsOf.AddDays(2) };
            return new[] { new TrainingEvidenceLink(row.EventId, row.AsOf, "feature", validation, "article"), new TrainingEvidenceLink(row.EventId, row.AsOf, "label", validation) };
        }).ToArray();
        var snapshot = sample with { Observations = observations, Labels = labels, EvidenceLinks = links };

        var original = DatasetEventModelTrainer.Train(snapshot, First.AddDays(110), new(Epochs: 20, EmbargoDays: 0));
        var replay = DatasetEventModelTrainer.Train(snapshot with { EvidenceLinks = links.Reverse().ToArray() }, First.AddDays(110), new(Epochs: 20, EmbargoDays: 0));
        var revised = DatasetEventModelTrainer.Train(snapshot with { Id = "new", EvidenceLinks = links.Select(link => link with { Validation = link.Validation with { Id = "new-" + link.Validation.Id, Rationale = "Revised assessment" } }).ToArray() },
            First.AddDays(110), new(Epochs: 20, EmbargoDays: 0));

        Assert.That(original.DatasetManifest!.EvidenceValidationIds, Has.Length.EqualTo(100));
        Assert.That(original.TrainingDataHash, Is.EqualTo(replay.TrainingDataHash));
        Assert.That(revised.TrainingDataHash, Is.Not.EqualTo(original.TrainingDataHash));
    }

    private static FrozenDocumentEvidence Evidence(string id) => new(id, "https://example.org/article", First, First, Hash, "Exact quoted evidence");
    private static EventEvidenceValidation Validation() => new("validation", "event", "policy", true, First.AddDays(2), First.AddDays(2),
        "reviewer", "manual-review", "Documented assessment", [Evidence("article")]);
    private static TrainingDatasetSnapshot Dataset() => new("dataset", "catalog", "instrument", "policy",
        new("schema", ["signal"], "Declared signal"), new("outcome", 2, "Two calendar days"),
        [new("event", First, First, [1.0])], [new("event", First, First.AddDays(2), First.AddDays(2), true, 0.02)],
        [new("event", First, "feature", Validation(), "article"), new("event", First, "label", Validation())]);
}
