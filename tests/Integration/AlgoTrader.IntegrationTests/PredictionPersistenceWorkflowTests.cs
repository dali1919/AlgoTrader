using System.Text.Json;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using AlgoTrader.Prediction;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class PredictionPersistenceWorkflowTests
{
    private static readonly DateTimeOffset FirstSession = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Cutoff = FirstSession.AddDays(110);
    private const string CountForecastsSql = "SELECT COUNT(*) FROM ai_forecasts";
    private const string ReadForecastSql = "SELECT forecast_json FROM ai_forecasts LIMIT 1";

    [Test]
    public async Task Controller_TrainReloadAndPredict_PersistsActualModelAndForecast()
    {
        await using var database = SqliteTestDatabase.Create(nameof(PredictionPersistenceWorkflowTests));
        var store = new PredictionSqliteStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var controller = new AiModelsController(store);
        var rows = Enumerable.Range(0, 100).Select(index => Row(index.ToString(), index)).ToArray();

        Assert.That(await controller.UpsertTrainingRowsAsync(rows, CancellationToken.None), Is.TypeOf<OkObjectResult>());
        var trained = (OkObjectResult)await controller.TrainModelAsync(
            new TrainEventModelRequest("policy", Cutoff, new TrainingOptions(Epochs: 500, EmbargoDays: 0)),
            CancellationToken.None);
        var model = (ModelArtifact)trained.Value!;
        var reloadedStore = new PredictionSqliteStore(database.ConnectionString);
        var reloaded = await reloadedStore.GetModelAsync(model.Id, CancellationToken.None);
        var forecastResult = (OkObjectResult)await new AiModelsController(reloadedStore).PredictAsync(
            new PredictEventRequest(model.Id, Cutoff.AddDays(1), [1.0]), CancellationToken.None);
        var forecast = (EventProbabilityForecast)forecastResult.Value!;

        Assert.That(reloaded, Is.Not.Null);
        Assert.That(reloaded!.Coefficients, Is.EqualTo(model.Coefficients));
        Assert.That(reloaded.TrainingDataHash, Is.EqualTo(model.TrainingDataHash));
        Assert.That(model.TrainSamples, Is.EqualTo(79));
        Assert.That(model.ValidationSamples, Is.EqualTo(20));
        Assert.That(forecast.Probability, Is.InRange(0.0, 1.0));
        Assert.That(forecast.ModelId, Is.EqualTo(model.Id));
        Assert.That(await controller.GetModelAsync(model.Id, CancellationToken.None), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.GetModelAsync("missing", CancellationToken.None), Is.TypeOf<NotFoundResult>());
        await using var connection = await database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = CountForecastsSql;
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.EqualTo(1));
        command.CommandText = ReadForecastSql;
        var persistedForecast = JsonSerializer.Deserialize<EventProbabilityForecast>((string)(await command.ExecuteScalarAsync())!);
        Assert.That(persistedForecast!.Probability, Is.EqualTo(forecast.Probability));
        Assert.That(persistedForecast.AsOf, Is.EqualTo(forecast.AsOf));
    }

    [Test]
    public async Task UpsertRowsAsync_InvalidRowAfterUpdate_RollsBackExistingAndNewRows()
    {
        await using var database = SqliteTestDatabase.Create(nameof(PredictionPersistenceWorkflowTests));
        var store = new PredictionSqliteStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var original = Row("original", 1);
        await store.UpsertRowsAsync([original], CancellationToken.None);

        Assert.ThrowsAsync<ArgumentException>(() => store.UpsertRowsAsync(
            [original with { Features = [999.0] }, Row("new", 2), Row("bad", 3) with { Features = [double.NaN] }],
            CancellationToken.None));
        var persisted = await store.GetMatureRowsAsync("policy", Cutoff, CancellationToken.None);

        Assert.That(persisted, Has.Length.EqualTo(1));
        Assert.That(persisted[0].EventId, Is.EqualTo("original"));
        Assert.That(persisted[0].Features, Is.EqualTo(original.Features));
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public async Task UpsertRowsAsync_NonfiniteOutcome_RejectsDataBeforeCommit(double value)
    {
        await using var database = SqliteTestDatabase.Create(nameof(PredictionPersistenceWorkflowTests));
        var store = new PredictionSqliteStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);

        Assert.ThrowsAsync<ArgumentException>(() => store.UpsertRowsAsync(
            [Row("bad", 1) with { ForwardAbnormalReturn = value }], CancellationToken.None));

        Assert.That(await store.GetMatureRowsAsync("policy", Cutoff, CancellationToken.None), Is.Empty);
    }

    [Test]
    public async Task GetMatureRowsAsync_OffsetsAndBoundary_UsesActualUtcAvailabilityWithoutLookahead()
    {
        await using var database = SqliteTestDatabase.Create(nameof(PredictionPersistenceWorkflowTests));
        var store = new PredictionSqliteStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var available = FirstSession.AddDays(2);
        var before = Row("before", 0) with { OutcomeKnownAt = available.AddMinutes(-30).ToOffset(TimeSpan.FromHours(3)) };
        var after = Row("after", 0) with { OutcomeKnownAt = available.AddMinutes(30).ToOffset(TimeSpan.FromHours(-3)) };
        await store.UpsertRowsAsync([before, after], CancellationToken.None);

        var visible = await store.GetMatureRowsAsync("policy", available.ToOffset(TimeSpan.FromHours(2)), CancellationToken.None);
        var atBoundary = await store.GetMatureRowsAsync("policy", after.OutcomeKnownAt, CancellationToken.None);
        var injection = await store.GetMatureRowsAsync("policy' OR 1=1 --", Cutoff, CancellationToken.None);

        Assert.That(visible.Select(row => row.EventId), Is.EqualTo(new[] { "before" }));
        Assert.That(atBoundary.Select(row => row.EventId), Is.EqualTo(new[] { "after", "before" }));
        Assert.That(injection, Is.Empty);
    }

    [Test]
    public async Task Controller_InvalidTrainingAndPrediction_ReturnsErrorsWithoutWritingForecasts()
    {
        await using var database = SqliteTestDatabase.Create(nameof(PredictionPersistenceWorkflowTests));
        var store = new PredictionSqliteStore(database.ConnectionString);
        await store.InitializeAsync(CancellationToken.None);
        var controller = new AiModelsController(store);
        var rows = Enumerable.Range(0, 100).Select(index => Row(index.ToString(), index)).ToArray();
        await store.UpsertRowsAsync(rows, CancellationToken.None);
        var model = EventProbabilityTrainer.Train("policy", rows, Cutoff, new TrainingOptions(Epochs: 500, EmbargoDays: 0));
        await store.SaveModelAsync(model, CancellationToken.None);

        Assert.That(await controller.TrainModelAsync(new TrainEventModelRequest(" ", Cutoff, null), CancellationToken.None),
            Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.TrainModelAsync(new TrainEventModelRequest("policy", DateTimeOffset.UtcNow.AddDays(1), null), CancellationToken.None),
            Is.TypeOf<BadRequestObjectResult>());
        Assert.That(await controller.TrainModelAsync(new TrainEventModelRequest("policy", Cutoff, new TrainingOptions(Epochs: 0)), CancellationToken.None),
            Is.TypeOf<BadRequestObjectResult>());
        var emptyTraining = (ObjectResult)await controller.TrainModelAsync(new TrainEventModelRequest("missing", Cutoff, null), CancellationToken.None);
        Assert.That(emptyTraining.StatusCode, Is.EqualTo(422));
        Assert.That(await controller.PredictAsync(new PredictEventRequest("missing", Cutoff, [1.0]), CancellationToken.None),
            Is.TypeOf<NotFoundResult>());
        Assert.That(await controller.PredictAsync(new PredictEventRequest(model.Id, Cutoff, [double.NaN]), CancellationToken.None),
            Is.TypeOf<BadRequestObjectResult>());
        var lookahead = (ObjectResult)await controller.PredictAsync(new PredictEventRequest(model.Id, Cutoff.AddTicks(-1), [1.0]), CancellationToken.None);
        Assert.That(lookahead.StatusCode, Is.EqualTo(422));
        Assert.ThrowsAsync<SqliteException>(() => store.SaveModelAsync(model with { Status = "changed" }, CancellationToken.None));
        Assert.That((await store.GetModelAsync(model.Id, CancellationToken.None))!.Status, Is.EqualTo(model.Status));
        Assert.ThrowsAsync<ArgumentException>(() => store.UpsertRowsAsync(Enumerable.Repeat(rows[0], 5001).ToArray(), CancellationToken.None));
        await using var connection = await database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = CountForecastsSql;
        Assert.That(Convert.ToInt32(await command.ExecuteScalarAsync()), Is.Zero);
    }

    private static EventFeatureRow Row(string id, int index) =>
        new(id, FirstSession.AddDays(index), FirstSession.AddDays(index + 1), "policy",
            [index % 2 == 0 ? 1.0 : -1.0], index % 2 == 0,
            index % 2 == 0 ? 0.02 : null, index % 2 == 0 ? "https://example.org/evidence" : null);
}
