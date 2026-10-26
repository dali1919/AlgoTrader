using System.Net.Http.Json;
using System.Net.Http;
using System.Net;
using System.Text.Json;
using AlgoTrader.Aggregation.ML;
using AlgoTrader.Aggregation;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Host.Controllers;
using AlgoTrader.MachineLearning;
using AlgoTrader.Persistence.MachineLearning.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

[TestFixture]
public sealed class AggregationMetaApiTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task Run_PromotedNativeModelAndPersistedSnapshot_ReturnsAuditableProbabilitiesOverHttp(bool includeMacro)
    {
        var database = Path.Combine(Path.GetTempPath(), "meta-api-" + Guid.NewGuid().ToString("N") + ".db");
        var now = DateTimeOffset.Parse("2020-01-01T00:00:00Z");
        var start = DateTimeOffset.Parse("2015-01-01T00:00:00Z");
        LightGbmMetaInput Input(int index, DateTimeOffset date)
        {
            var distribution = Enumerable.Range(0, 3).Select(label => label == index % 3 ? .8 : .1).ToArray();
            var technical = new MulticlassEngineSignal("Technical", "technical-model", "AAPL", "api-target", 63, "USD",
                ["Down", "Stable", "Up"], date, date.AddDays(-1), distribution);
            return new(technical, technical with
            {
                Engine = "Fundamental",
                ModelId = "fundamental-model"
            }, "Equity", [], "OutOfSample",
                Macro: includeMacro ? technical with
                {
                    Engine = "Macro",
                    ModelId = "macro-model"
                } : null);
        }
        var settings = new LightGbmMetaOptions(NumberOfIterations: 10, MinimumExampleCountPerLeaf: 5,
            Partition: new LearnedEnsembleOptions(MinimumClassSupport: 3, MinimumTrainingDates: 20, MinimumCalibrationRows: 15, MinimumCalibrationDates: 10));
        settings = settings with
        {
            MacroTarget = includeMacro ? MetaTargetDefinition.From(Input(0, start).Technical) : null
        };
        var model = new LightGbmMetaTrainer().Train(Enumerable.Range(0, 400).Select(index => new LightGbmMetaRow(
            Input(index, start.AddDays(index)), start.AddDays(index + 100), index % 3)).ToArray(), settings, start.AddDays(550), ["AAPL"]);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<TimeProvider>(new FixedClock(now));
        builder.Services.AddLightGbmMetaAggregation(new()
        {
            Enabled = true
        }, target => new SqliteMlResearchStore(
            "Data Source=" + database, LightGbmMetaModel.Engine, target));
        builder.Services.AddControllers().AddApplicationPart(typeof(AggregationMlController).Assembly);
        await using var app = builder.Build();
        app.MapControllers();
        try
        {
            await app.StartAsync();
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            using var client = new HttpClient { BaseAddress = new Uri(addresses.Addresses.Single()) };
            var snapshot = LightGbmMetaFeatures.CreateSnapshot(Input(2, now.AddMinutes(-1)), settings, now);
            var request = new MetaAggregationRequest(model.TargetId, snapshot.Id);
            var store = new SqliteMlResearchStore("Data Source=" + database, LightGbmMetaModel.Engine, model.TargetId);
            await store.InitializeAsync();
            var artifact = await new LightGbmMetaRepository(store).StageAsync(model, now.AddDays(-3));
            await store.SaveFeaturesAsync(snapshot);

            using var inactive = await client.PostAsJsonAsync("/api/agents/aggregation/ml/run", request);
            Assert.That(inactive.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            await store.PromoteAsync(new(artifact, null, model.TargetId, model.SchemaId, now.AddDays(-2), now.AddDays(-1),
                200, 100, .1, .2, null, .01, null, new string('a', 64), new string('b', 64), true), null, now);
            using var response = await client.PostAsJsonAsync("/api/agents/aggregation/ml/run", request);
            var forecast = await response.Content.ReadFromJsonAsync<MetaAggregationForecast>();

            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(forecast!.ModelId, Is.EqualTo(model.Id));
            Assert.That(forecast.MacroTarget is not null, Is.EqualTo(includeMacro));
            Assert.That(forecast.SnapshotId, Is.EqualTo(snapshot.Id));
            Assert.That(forecast.Mode, Is.EqualTo("LightGbmMeta"));
            Assert.That(forecast.Probabilities.Sum(), Is.EqualTo(1).Within(1e-9));
            using var batchResponse = await client.PostAsJsonAsync("/api/agents/aggregation/ml/run-batch", new MetaAggregationBatchRequest("AAPL",
                [new("Medium", 63, model.TargetId, snapshot.Id), new("Long", 252, "unqualified-long-target", "missing-long-snapshot")]));
            var batch = await batchResponse.Content.ReadFromJsonAsync<MetaAggregationBatchResult>();
            Assert.That(batchResponse.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(batch!.Horizons[0].Forecast!.FutureTrend, Is.AnyOf(model.ClassOrder));
            Assert.That(batch.Horizons[1].Status, Is.EqualTo("Unavailable"));
            Assert.That(batch.Horizons[1].Forecast, Is.Null);
            using var missing = await client.PostAsJsonAsync("/api/agents/aggregation/ml/run", request with
            {
                SnapshotId = "absent"
            });
            Assert.That(missing.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
            var configuration = await client.GetFromJsonAsync<JsonElement>("/api/agents/aggregation/ml/configuration");
            Assert.That(configuration.GetProperty("enabled").GetBoolean(), Is.True);
        }
        finally
        {
            await app.StopAsync();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(database);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
