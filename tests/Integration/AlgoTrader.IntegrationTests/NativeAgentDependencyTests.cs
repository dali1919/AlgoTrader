using System.Text.Json;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class NativeAgentDependencyTests
{
    [Test]
    public async Task FreezeAsync_DerivedParentComputedAfterCutoff_UsesItsVerifiedInputCutoffRatherThanInventingNewSourceAvailability()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NativeAgentDependencyTests));
        var macro = new SqliteMacroSourceStore(database.ConnectionString);
        await macro.InitializeAsync(CancellationToken.None);
        var now = DateTimeOffset.UtcNow;
        await macro.SaveAsync("GDP", new(2024, 1, 1), 100, now.AddDays(-1), "ALFRED-vintage", CancellationToken.None);
        var source = (await macro.ReadVintagesAsync("GDP", now.AddSeconds(1), "StrictObservedAsOf", CancellationToken.None)).Single();
        var cutoff = now.AddSeconds(1);
        var context = new AnalysisContext("macro-workflow", cutoff, 5, "days", "StrictObservedAsOf", "native-source-v1", ["GDP"],
            [new("macro", source.VersionId, ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(source)), source.AvailableAtUtc)], "macro-v1", new string('A', 64));
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);
        await snapshots.FreezeAsync(context, CancellationToken.None);
        var contracts = new SqliteAgentContractStore(database.ConnectionString, new EvidenceTestClock(cutoff.AddMinutes(1)));
        await contracts.SaveResultAsync(new("parent", "Macro", context, "complete", "Macro/v1", "{}", cutoff, [], []), CancellationToken.None);
        var parent = (await contracts.GetResultAsync("parent", CancellationToken.None))!;
        var aggregation = context with { RequestKey = "aggregation", AlgorithmVersion = "aggregation-v1",
            Inputs = [new("agent-result", parent.Id, ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(parent)), cutoff)] };

        var frozen = await snapshots.FreezeAsync(aggregation, CancellationToken.None);

        Assert.That(frozen.Context.Inputs.Single().VersionId, Is.EqualTo(parent.Id));
        Assert.That(parent.RecordedAtUtc, Is.GreaterThan(cutoff));
        Assert.ThrowsAsync<ArgumentException>(() => snapshots.FreezeAsync(aggregation with { RequestKey = "wrong-parent-horizon", Horizon = 10 }, CancellationToken.None));
        await contracts.SaveResultAsync(new("aggregate", "Aggregation", aggregation, "complete", "Aggregation/v1", "{}", cutoff, [], [parent.Id]), CancellationToken.None);
        Assert.That((await contracts.GetResultAsync("aggregate", CancellationToken.None))!.ParentResultIds, Is.EqualTo(new[] { parent.Id }));
    }
}
