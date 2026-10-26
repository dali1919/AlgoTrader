using AlgoTrader.Fundamental.ML;
using AlgoTrader.Persistence.MachineLearning.Sqlite;
using Microsoft.Data.Sqlite;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class FundamentalPersistenceTests
{
    [Test]
    public async Task StageAsync_RealIsolatedDatabase_ReopensIntactCandidateWithoutPromotion()
    {
        var folder = Path.Combine(Path.GetTempPath(), "fundamental-db-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var model = FundamentalTrainerTests.CreateModel();
            var store = new SqliteMlResearchStore("Data Source=" + Path.Combine(folder, "ml.db"), "fundamental", model.Options.TargetId);
            await store.InitializeAsync();
            var repository = new FundamentalModelRepository(store);

            var artifactId = await repository.StageAsync(model, DateTimeOffset.UtcNow);
            var reopenedStore = new SqliteMlResearchStore("Data Source=" + Path.Combine(folder, "ml.db"), "fundamental", model.Options.TargetId);
            var reopened = await new FundamentalModelRepository(reopenedStore).ReadAsync(artifactId);

            Assert.That(reopened!.Id, Is.EqualTo(model.Id));
            Assert.That(reopened.Pipeline, Is.EqualTo(model.Pipeline));
            Assert.That((await reopenedStore.ReadRegistryAsync()).CurrentId, Is.Null);
            Assert.That((await reopenedStore.ReadRegistryAsync()).CandidateId, Is.EqualTo(artifactId));
            Assert.That(await repository.ReadAsync("missing"), Is.Null);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public void StageAsync_ArtificialPastStaging_RejectsCaptureBackdating()
    {
        var model = FundamentalTrainerTests.CreateModel();
        var repository = new FundamentalModelRepository(new SqliteMlResearchStore("Data Source=:memory:", "fundamental"));

        Assert.ThrowsAsync<ArgumentException>(async () => await repository.StageAsync(model, model.CalibrationKnowledgeThrough));
    }
}
