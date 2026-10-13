using AlgoTrader.Domain;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Infrastructure;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;

namespace AlgoTrader.IntegrationTests;

public sealed class TrainingDatasetApiWorkflowTests
{
    private static readonly DateTimeOffset First = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Cutoff = First.AddDays(110);

    [Test]
    public async Task Controllers_TrainReloadPredictDataset_KeepSchemaAndDatasetManifest()
    {
        await using var database = SqliteTestDatabase.Create(nameof(TrainingDatasetApiWorkflowTests));
        var datasets = await InitializeAsync(database);
        var snapshot = Snapshot();
        var datasetApi = new TrainingDatasetsController(datasets);
        Assert.That(await datasetApi.SaveAsync(snapshot, CancellationToken.None), Is.TypeOf<OkObjectResult>());
        Assert.That(await datasetApi.GetAsync(snapshot.Id, CancellationToken.None), Is.TypeOf<OkObjectResult>());
        Assert.That(await datasetApi.GetAsync("missing", CancellationToken.None), Is.TypeOf<NotFoundResult>());
        var models = new PredictionSqliteStore(database.ConnectionString);
        await models.InitializeAsync(CancellationToken.None);
        // Conflicting legacy values must not participate in explicitly selected dataset training.
        await models.UpsertRowsAsync([new("legacy", First, First.AddDays(2), "policy", [999.0], false, null)], CancellationToken.None);
        var controller = new AiModelsController(models, datasets);

        var result = (OkObjectResult)await controller.TrainModelAsync(new("policy", Cutoff, new(Epochs: 20, EmbargoDays: 0), snapshot.Id), CancellationToken.None);
        var trained = (ModelArtifact)result.Value!;
        var reloaded = (await new PredictionSqliteStore(database.ConnectionString).GetModelAsync(trained.Id, CancellationToken.None))!;
        var forecast = await controller.PredictAsync(new(reloaded.Id, Cutoff, [1.0], "schema"), CancellationToken.None);

        Assert.That(forecast, Is.TypeOf<OkObjectResult>());
        Assert.That(reloaded.DatasetManifest, Is.EqualTo(trained.DatasetManifest));
        Assert.That(reloaded.DatasetManifest!.DatasetVersionId, Is.EqualTo(snapshot.Id));
        Assert.That(reloaded.TrainingDataHash, Is.EqualTo(DatasetEventModelTrainer.Train(snapshot, Cutoff, new(Epochs: 20, EmbargoDays: 0)).TrainingDataHash));
        Assert.That(await controller.PredictAsync(new(reloaded.Id, Cutoff, [1.0], "wrong-schema"), CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.PredictAsync(new(reloaded.Id, Cutoff, [1.0]), CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
    }

    [Test]
    public async Task Controllers_InvalidDatasetAndSelection_ReturnErrorsWithoutFallback()
    {
        await using var database = SqliteTestDatabase.Create(nameof(TrainingDatasetApiWorkflowTests));
        var datasets = await InitializeAsync(database);
        var snapshot = Snapshot();
        var api = new TrainingDatasetsController(datasets);
        var models = new PredictionSqliteStore(database.ConnectionString);
        await models.InitializeAsync(CancellationToken.None);
        var controller = new AiModelsController(models, datasets);

        Assert.That(await api.SaveAsync(snapshot with { Observations = [] }, CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await api.SaveAsync(snapshot with { InstrumentId = "missing" }, CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        await api.SaveAsync(snapshot, CancellationToken.None);
        var conflict = (ObjectResult)await api.SaveAsync(snapshot with { Category = "different" }, CancellationToken.None);
        Assert.That(conflict.StatusCode, Is.EqualTo(422));
        Assert.That(await controller.TrainModelAsync(new("policy", Cutoff, null, "missing"), CancellationToken.None), Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.TrainModelAsync(new("different", Cutoff, null, snapshot.Id), CancellationToken.None), Is.TypeOf<BadRequestObjectResult>());
        var unavailable = (ObjectResult)await new AiModelsController(models).TrainModelAsync(new("policy", Cutoff, null, snapshot.Id), CancellationToken.None);
        Assert.That(unavailable.StatusCode, Is.EqualTo(422));
    }

    private static async Task<SqliteTrainingDatasetStore> InitializeAsync(SqliteTestDatabase database)
    {
        var catalogs = new SqliteInstrumentCatalogStore(database.ConnectionString);
        await catalogs.InitializeAsync(CancellationToken.None);
        await catalogs.SaveAsync(new("catalog", [new("instrument", "ETF", "ETF", "USD", "US_LISTED", "UTC", "ETF", "US_ETF")],
            [new("INDEX", "Index")], [new("instrument", "provider", "ETF", new(2020, 1, 1))],
            [new("INDEX", "instrument", true, "Approximation", new(2020, 1, 1))],
            [new("default", "INDEX", new(2020, 1, 1))]), CancellationToken.None);
        var datasets = new SqliteTrainingDatasetStore(database.ConnectionString);
        await datasets.InitializeAsync(CancellationToken.None);
        return datasets;
    }

    private static TrainingDatasetSnapshot Snapshot() => new("dataset", "catalog", "instrument", "policy",
        new("schema", ["z-score"], "Standardized return"), new("label", 2, "Two calendar days"),
        Enumerable.Range(0, 100).Select(index => new TrainingFeatureObservation(index.ToString(), First.AddDays(index), First.AddDays(index), [index % 2 == 0 ? 1.0 : -1.0])).ToArray(),
        Enumerable.Range(0, 100).Select(index => new TrainingOutcomeLabel(index.ToString(), First.AddDays(index), First.AddDays(index + 2), First.AddDays(index + 2), index % 2 == 0, 0.02)).ToArray());
}
