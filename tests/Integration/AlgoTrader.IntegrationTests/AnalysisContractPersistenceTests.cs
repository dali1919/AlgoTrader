using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class AnalysisContractPersistenceTests
{
    [Test]
    public async Task SaveResultAsync_ExactReplayAfterRestart_PreservesContextPayloadAndRecordingTime()
    {
        await using var database = SqliteTestDatabase.Create(nameof(AnalysisContractPersistenceTests));
        var store = new SqliteAgentContractStore(database.ConnectionString, new EvidenceTestClock(new(2020, 1, 3, 0, 0, 0, TimeSpan.Zero)));
        await store.InitializeAsync(CancellationToken.None);
        var context = Context();
        var result = Result(context);

        await store.SaveContextAsync(context, CancellationToken.None);
        await store.SaveResultAsync(result, CancellationToken.None);
        var restarted = new SqliteAgentContractStore(database.ConnectionString, new EvidenceTestClock(new(2020, 1, 4, 0, 0, 0, TimeSpan.Zero)));
        await restarted.SaveResultAsync(result, CancellationToken.None);
        var loaded = await restarted.GetResultAsync(result.Id, CancellationToken.None);

        Assert.That(loaded!.PayloadJson, Is.EqualTo(result.PayloadJson));
        Assert.That(loaded.RecordedAtUtc, Is.EqualTo(result.RecordedAtUtc));
        Assert.That(loaded.Context.AsOfUtc, Is.EqualTo(context.AsOfUtc));
        Assert.ThrowsAsync<InvalidOperationException>(() => restarted.SaveContextAsync(context with { Horizon = 10 }, CancellationToken.None));
        Assert.ThrowsAsync<InvalidOperationException>(() => restarted.SaveResultAsync(result with { PayloadJson = "{\"changed\":true}" }, CancellationToken.None));
        Assert.That(await restarted.GetResultAsync("missing", CancellationToken.None), Is.Null);
    }

    [Test]
    public async Task SaveResultAsync_MissingOrIncompatibleParent_RejectsWithoutPartialPublication()
    {
        await using var database = SqliteTestDatabase.Create(nameof(AnalysisContractPersistenceTests));
        var store = new SqliteAgentContractStore(database.ConnectionString, new EvidenceTestClock(new(2020, 1, 3, 0, 0, 0, TimeSpan.Zero)));
        await store.InitializeAsync(CancellationToken.None);
        var context = Context();
        await store.SaveContextAsync(context, CancellationToken.None);

        Assert.ThrowsAsync<ArgumentException>(() => store.SaveResultAsync(Result(context) with { ParentResultIds = ["missing"] }, CancellationToken.None));
        Assert.That(await store.GetResultAsync("result", CancellationToken.None), Is.Null);
        var parentContext = context with { RequestKey = "parent", Horizon = 10 };
        await store.SaveContextAsync(parentContext, CancellationToken.None);
        await store.SaveResultAsync(Result(parentContext) with { Id = "parent-result", Agent = "Macro", PayloadSchema = "Macro/1" }, CancellationToken.None);
        Assert.ThrowsAsync<ArgumentException>(() => store.SaveResultAsync(Result(context) with { ParentResultIds = ["parent-result"] }, CancellationToken.None));
    }

    private static AnalysisContext Context() => new("request", new(2020, 1, 2, 0, 0, 0, TimeSpan.Zero), 5, "days",
        "HistoricalReconstruction", "v1", ["SPY"], [new("document", "document:extraction:1", new string('A', 64), new(2020, 1, 2, 0, 0, 0, TimeSpan.Zero))],
        "method-v1", new string('B', 64));

    private static AgentResultEnvelope Result(AnalysisContext context) => new("result", "News", context, "complete", "News/1", "{}",
        new(2020, 1, 3, 0, 0, 0, TimeSpan.Zero), [], []);
}
