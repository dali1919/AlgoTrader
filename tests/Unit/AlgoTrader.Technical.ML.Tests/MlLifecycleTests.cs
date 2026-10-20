using AlgoTrader.MachineLearning;
using AlgoTrader.Persistence.MachineLearning.Sqlite;
using NUnit.Framework;

namespace AlgoTrader.Technical.ML.Tests;

public sealed class MlLifecycleTests
{
    [Test]
    public async Task Store_ImmutableFeatureVersions_PreserveFirstReceiptAndRejectCorruption()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ml-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var store = new SqliteMlResearchStore("Data Source=" + Path.Combine(directory, "ml.db"), "technical");
            await store.InitializeAsync();
            var row = MlFeatureSnapshot.Create("technical", "A", At(10), At(20), "schema", new string('A', 64), [1, 2]);

            await store.SaveFeaturesAsync(row);
            await store.SaveFeaturesAsync(row with { RecordedAt = At(21) });

            Assert.That(await store.ReadFeaturesAsync(row.Id, At(19)), Is.Null);
            var restored = await store.ReadFeaturesAsync(row.Id, At(20));
            Assert.That(restored!.Values, Is.EqualTo(row.Values));
            Assert.That(restored.RecordedAt, Is.EqualTo(At(20)));
            var scoped = new SqliteMlResearchStore("Data Source=" + Path.Combine(directory, "ml.db"), "technical", "relative-target");
            await scoped.InitializeAsync();
            Assert.That((await scoped.ReadRegistryAsync()).CurrentId, Is.Null);
            Assert.ThrowsAsync<ArgumentException>(() => scoped.StageCandidateAsync(MlModelArtifact.Create("technical", "other-target", "s", At(9), [1]), At(20)));
            Assert.ThrowsAsync<ArgumentException>(() => store.SaveFeaturesAsync(row with { Values = [999, 2] }));
            Assert.ThrowsAsync<ArgumentException>(() => store.SaveFeaturesAsync(row with { EngineId = "macro" }));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
    }

    [Test]
    public async Task Registry_ApprovedCandidateLeaseAndRollback_AreAtomicAndDurable()
    {
        var directory = Path.Combine(Path.GetTempPath(), "ml-registry-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var connection = "Data Source=" + Path.Combine(directory, "ml.db");
            var store = new SqliteMlResearchStore(connection, "technical");
            await store.InitializeAsync();
            var first = MlModelArtifact.Create("technical", "target", "schema", At(9), [1, 2]);
            var second = MlModelArtifact.Create("technical", "target", "schema", At(9), [3, 4]);
            var rows = Points(.9);
            var policy = new MlPromotionPolicy(MinimumRows: 40, MinimumSessions: 20, MinimumAssets: 1, BootstrapReplicates: 100);

            await store.StageCandidateAsync(first, At(80));
            var rejected = MlValidation.Compare(first, null, Points(.1), At(80), policy);
            Assert.That(rejected.Approved, Is.False);
            Assert.ThrowsAsync<InvalidOperationException>(() => store.PromoteAsync(rejected, null, At(80)));
            var approved = MlValidation.Compare(first, null, rows, At(80), policy);
            Assert.That(approved.Approved, Is.True);
            await store.PromoteAsync(approved, null, At(80));
            await store.StageCandidateAsync(second, At(81));
            var comparison = MlValidation.Compare(second, first, rows.Select(row => row with { CurrentProbability = .5 }).ToArray(), At(81), policy);
            Assert.ThrowsAsync<InvalidOperationException>(() => store.PromoteAsync(comparison, "stale-id", At(81)));
            await store.PromoteAsync(comparison, first.Id, At(81));
            var reopened = new SqliteMlResearchStore(connection, "technical");
            Assert.That((await reopened.ReadRegistryAsync()).CurrentId, Is.EqualTo(second.Id));
            await reopened.RollbackAsync(second.Id, At(82));
            Assert.That((await reopened.ReadRegistryAsync()).CurrentId, Is.EqualTo(first.Id));
            Assert.That((await reopened.ReadArtifactAsync(first.Id))!.Payload, Is.EqualTo(first.Payload));
            Assert.That(MlRetrainingSchedule.IsDue(At(100), At(99)), Is.False);
            Assert.That(MlRetrainingSchedule.IsDue(At(140), At(99)), Is.True);
            Assert.ThrowsAsync<InvalidOperationException>(() => reopened.RollbackAsync(second.Id, At(83)));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(directory, true);
        }
    }

    [Test]
    public void Validation_ImmatureOrInSampleEvidence_RejectsPromotion()
    {
        var candidate = MlModelArtifact.Create("technical", "target", "schema", At(9), [1]);
        var policy = new MlPromotionPolicy(MinimumRows: 40, MinimumSessions: 20, MinimumAssets: 1, BootstrapReplicates: 100);

        Assert.Throws<ArgumentException>(() => MlValidation.Compare(candidate, null, Points(.9), At(30), policy));
        Assert.Throws<ArgumentException>(() => MlValidation.Compare(candidate with { KnowledgeThrough = At(20) }, null, Points(.9), At(80), policy));
        Assert.Throws<ArgumentException>(() => MlValidation.Compare(candidate, candidate with { TargetId = "other" }, Points(.9), At(80), policy));
        Assert.That(MlValidation.Compare(candidate, null, Points(.9).Take(10).ToArray(), At(80), policy).Approved, Is.False);
        Assert.Throws<ArgumentException>(() => new MlPromotionPolicy(BlockSessions: 0).Validate());
    }

    private static MlValidationPoint[] Points(double correct) => Enumerable.Range(10, 50).Select(i =>
        new MlValidationPoint("A", At(i), At(i + 5), i % 2 == 0, i % 2 == 0 ? correct : 1 - correct, .5)).ToArray();
    private static DateTimeOffset At(int day) => TechnicalArchitectureTests.At(day);
}
