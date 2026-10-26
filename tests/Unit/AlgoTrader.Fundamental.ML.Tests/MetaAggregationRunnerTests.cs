using AlgoTrader.Aggregation;
using AlgoTrader.Aggregation.ML;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.MachineLearning;
using AlgoTrader.Persistence.MachineLearning.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class MetaAggregationRunnerTests
{
    [Test]
    public async Task RunAsync_StagedModelAndSnapshot_RequiresPromotionAndReplaysFromIsolatedDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".db");
        var model = LightGbmMetaTests.Model();
        var now = DateTimeOffset.Parse("2020-01-01T00:00:00Z");
        var options = new MetaAggregationOptions { Enabled = true };
        try
        {
            var services = new ServiceCollection();
            services.AddSingleton<TimeProvider>(new FixedClock(now));
            services.AddLightGbmMetaAggregation(options, target => new SqliteMlResearchStore("Data Source=" + path,
                LightGbmMetaModel.Engine, target));
            using var provider = services.BuildServiceProvider();
            var store = new SqliteMlResearchStore("Data Source=" + path, LightGbmMetaModel.Engine, model.TargetId);
            await store.InitializeAsync();
            var repository = new LightGbmMetaRepository(store);
            var artifactId = await repository.StageAsync(model, now.AddDays(-3));
            var input = LightGbmMetaTests.Input(2, now.AddMinutes(-1));
            var snapshot = LightGbmMetaFeatures.CreateSnapshot(input, model.Options, now);
            await store.SaveFeaturesAsync(snapshot);
            var runner = provider.GetRequiredService<MetaAggregationRunner>();
            var request = new MetaAggregationRequest(model.TargetId, snapshot.Id);

            Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(request, CancellationToken.None));
            await store.PromoteAsync(new(artifactId, null, model.TargetId, model.SchemaId, now.AddDays(-2), now.AddDays(-1),
                200, 100, .1, .2, null, .01, null, new string('a', 64), new string('b', 64), true), null, now);
            var prediction = await runner.RunAsync(request, CancellationToken.None);
            var batch = await runner.RunManyAsync(new("AAPL", [new("Medium", 63, model.TargetId, snapshot.Id),
                new("Long", 252, "unqualified-long-target", "missing-long-snapshot")]), CancellationToken.None);
            Assert.That(batch.Horizons[0].Forecast!.HorizonSessions, Is.EqualTo(63));
            Assert.That(batch.Horizons[1].Status, Is.EqualTo("Unavailable"));
            Assert.That(batch.Horizons[1].Forecast, Is.Null);
            var reopened = await new LightGbmMetaRepository(new SqliteMlResearchStore("Data Source=" + path,
                LightGbmMetaModel.Engine, model.TargetId)).ReadAsync(artifactId);

            Assert.That(prediction.Mode, Is.EqualTo("LightGbmMeta"));
            Assert.That(prediction.ModelId, Is.EqualTo(model.Id));
            Assert.That(prediction.SnapshotId, Is.EqualTo(snapshot.Id));
            Assert.That(prediction.Probabilities, Is.EqualTo(new LightGbmMetaPredictor(reopened!).Predict(snapshot).Probabilities));
            Assert.That(prediction.IssuedAt, Is.EqualTo(now));
            var staleInput = LightGbmMetaTests.Input(2, now.AddDays(-3));
            var stale = LightGbmMetaFeatures.CreateSnapshot(staleInput, model.Options, now);
            await store.SaveFeaturesAsync(stale);
            Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(request with { SnapshotId = stale.Id }, CancellationToken.None));
            var futureInput = LightGbmMetaFeatures.CreateSnapshot(input, model.Options, now.AddMinutes(1));
            // The same feature identity with a later recording time must not replace retained evidence.
            await store.SaveFeaturesAsync(futureInput);
            Assert.That((await store.ReadFeaturesAsync(snapshot.Id, now))!.RecordedAt, Is.EqualTo(now));
            Assert.ThrowsAsync<KeyNotFoundException>(() => runner.RunAsync(request with { SnapshotId = "absent" }, CancellationToken.None));
            Assert.ThrowsAsync<InvalidOperationException>(() => new MetaAggregationRunner(new LightGbmAggregationService(new MetaAggregationOptions(),
                provider.GetRequiredService<MetaAggregationStoreFactory>(), new FixedClock(now)), new FixedClock(now)).RunAsync(request, CancellationToken.None));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(path);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
