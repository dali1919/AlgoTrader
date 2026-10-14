using System.Text.Json;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace AlgoTrader.IntegrationTests;

public sealed class TrainingEvidenceLineageTests
{
    private static readonly DateTimeOffset First = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const string Text = "Published policy statement supporting the explicitly reviewed event classification.";
    private SqliteTestDatabase _database = null!;
    private SqliteTrainingDatasetStore _datasets = null!;
    private SqliteEventEvidenceStore _evidence = null!;
    private EvidenceTestClock _clock = null!;

    [SetUp]
    public async Task SetUpAsync()
    {
        _database = SqliteTestDatabase.Create(nameof(TrainingEvidenceLineageTests));
        using var http = new HttpClient();
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(_database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        await HistoricalDocumentIntegritySchema.InitializeAsync(_database.ConnectionString, CancellationToken.None);
        var archive = new ResearchArchive(_database.ConnectionString);
        await archive.InitializeAsync(CancellationToken.None);
        await archive.SaveAsync(new("article", "https://example.org/article", Text, "Publisher", First, First, First, "archive-capture"), CancellationToken.None);
        var catalogs = new SqliteInstrumentCatalogStore(_database.ConnectionString);
        await catalogs.InitializeAsync(CancellationToken.None);
        await catalogs.SaveAsync(new("catalog", [new("instrument", "ETF", "ETF", "USD", "US_LISTED", "UTC", "ETF", "US_ETF")],
            [new("INDEX", "Index")], [new("instrument", "provider", "ETF", new(2020, 1, 1))],
            [new("INDEX", "instrument", true, "Approximation", new(2020, 1, 1))], [new("default", "INDEX", new(2020, 1, 1))]), CancellationToken.None);
        _clock = new(First.AddDays(2));
        _evidence = new(_database.ConnectionString, _clock);
        await _evidence.InitializeAsync(CancellationToken.None);
        _datasets = new(_database.ConnectionString);
        await _datasets.InitializeAsync(CancellationToken.None);
    }

    [TearDown]
    public async Task TearDownAsync() => await _database.DisposeAsync();

    [TestCase("missing")]
    [TestCase("forged")]
    public async Task SaveAsync_UnregisteredOrAlteredValidation_RejectsDataset(string defect)
    {
        var validation = await SaveValidationAsync("event", First.AddDays(2));
        validation = defect == "missing" ? validation with { Id = "missing" } : validation with { Rationale = "Altered assessment" };
        var dataset = Dataset(validation);

        Assert.ThrowsAsync<ArgumentException>(() => _datasets.SaveAsync(dataset, CancellationToken.None));

        Assert.That(await _datasets.GetAsync("dataset", CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task SaveAsync_StrictReferencesReplayAndLegacyCompatibility_PreservesImmutableLineage()
    {
        var validation = await SaveValidationAsync("event", First.AddDays(2));
        var dataset = Dataset(validation);

        await _datasets.SaveAsync(dataset, CancellationToken.None);
        await _datasets.SaveAsync(dataset with { EvidenceLinks = dataset.EvidenceLinks!.Reverse().ToArray() }, CancellationToken.None);
        var loaded = await new SqliteTrainingDatasetStore(_database.ConnectionString).GetAsync("dataset", CancellationToken.None);
        await _datasets.SaveAsync(dataset with { Id = "legacy", EvidenceLinks = null }, CancellationToken.None);
        var legacy = await _datasets.GetAsync("legacy", CancellationToken.None);

        Assert.That(loaded!.EvidenceLinks, Has.Length.EqualTo(2));
        Assert.That(loaded.EvidenceLinks![0].Validation.Evidence[0].ContentHash, Is.EqualTo(ContentFingerprint.ComputeSha256Hex(Text)));
        Assert.That(legacy!.EvidenceLinks, Is.Null);
        Assert.That(JsonSerializer.Serialize(legacy), Does.Not.Contain("EvidenceLinks"));
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM training_evidence_links;";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(2));
        command.CommandText = "DELETE FROM training_evidence_links;";
        Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(async () => await command.ExecuteNonQueryAsync());
    }

    [Test]
    public async Task Controller_ChronologicalValidatedDatasetTraining_RetainsExactEvidenceManifest()
    {
        var observations = new List<TrainingFeatureObservation>();
        var labels = new List<TrainingOutcomeLabel>();
        var links = new List<TrainingEvidenceLink>();
        for (var index = 0; index < 100; index++)
        {
            var id = index.ToString();
            var asOf = First.AddDays(index);
            var validation = await SaveValidationAsync(id, asOf.AddDays(2));
            observations.Add(new(id, asOf, asOf, [index % 2 == 0 ? 1.0 : -1.0]));
            labels.Add(new(id, asOf, asOf.AddDays(2), asOf.AddDays(2), true, 0.02));
            links.Add(new(id, asOf, "feature", validation, "article"));
            links.Add(new(id, asOf, "label", validation));
        }
        var snapshot = Dataset(links[0].Validation) with { Observations = observations.ToArray(), Labels = labels.ToArray(), EvidenceLinks = links.ToArray() };
        await _datasets.SaveAsync(snapshot, CancellationToken.None);
        var models = new PredictionSqliteStore(_database.ConnectionString);
        await models.InitializeAsync(CancellationToken.None);
        var controller = new AiModelsController(models, _datasets);

        var result = (OkObjectResult)await controller.TrainModelAsync(new("policy", First.AddDays(110), new(Epochs: 20, EmbargoDays: 0), "dataset"), CancellationToken.None);
        var model = (ModelArtifact)result.Value!;
        var reloaded = await models.GetModelAsync(model.Id, CancellationToken.None);

        Assert.That(reloaded!.DatasetManifest!.EvidenceValidationIds, Has.Length.EqualTo(100));
        Assert.That(reloaded.DatasetManifest.ContentHash, Is.EqualTo(ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(await _datasets.GetAsync("dataset", CancellationToken.None)))));
    }

    [Test]
    public async Task InitializeAsync_ExistingVersionOneDataset_PreservesHashesAndIdempotentReplay()
    {
        var validation = await SaveValidationAsync("event", First.AddDays(2));
        var legacy = Dataset(validation) with { Id = "legacy-upgrade", EvidenceLinks = null };
        await _datasets.SaveAsync(legacy, CancellationToken.None);
        await using var db = await _database.OpenConnectionAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT content_hash FROM training_dataset_versions WHERE id='legacy-upgrade';";
        var originalHash = (string)(await command.ExecuteScalarAsync())!;
        // Leave the exact version-one schema/data/ledger, as created before this increment.
        command.CommandText = """
            DROP TABLE training_evidence_links;
            DROP TABLE event_validation_evidence;
            DROP TABLE event_evidence_validations;
            DELETE FROM data_model_migrations WHERE component='event-evidence'
                OR (component='training-datasets' AND version=2);
            """;
        await command.ExecuteNonQueryAsync();
        var restarted = new SqliteTrainingDatasetStore(_database.ConnectionString);

        await restarted.InitializeAsync(CancellationToken.None);
        await restarted.SaveAsync(legacy, CancellationToken.None);
        var loaded = await restarted.GetAsync(legacy.Id, CancellationToken.None);

        Assert.That(loaded!.EvidenceLinks, Is.Null);
        command.CommandText = "SELECT content_hash FROM training_dataset_versions WHERE id='legacy-upgrade';";
        Assert.That(await command.ExecuteScalarAsync(), Is.EqualTo(originalHash));
        command.CommandText = "SELECT COUNT(*) FROM data_model_migrations WHERE component='training-datasets';";
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(2));
    }

    private async Task<EventEvidenceValidation> SaveValidationAsync(string eventId, DateTimeOffset reviewedAt)
    {
        _clock.Now = reviewedAt;
        return await _evidence.SaveAsync(new("validation-" + eventId, eventId, "policy", true, reviewedAt,
            "reviewer", "manual-review", "Reviewed classification", [new("article", ContentFingerprint.ComputeSha256Hex(Text), Text)]), CancellationToken.None);
    }

    private static TrainingDatasetSnapshot Dataset(EventEvidenceValidation validation) => new("dataset", "catalog", "instrument", "policy",
        new("schema", ["signal"], "Declared signal"), new("outcome", 2, "Two calendar days"),
        [new("event", First, First, [1.0])], [new("event", First, First.AddDays(2), First.AddDays(2), true, 0.02)],
        [new("event", First, "feature", validation, "article"), new("event", First, "label", validation)]);
}
