using System.Text.Json;
using AlgoTrader.Aggregation;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Domain;
using AlgoTrader.Host.Controllers;
using AlgoTrader.Infrastructure;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace AlgoTrader.IntegrationTests;

public sealed class AggregationWorkflowTests
{
    private static readonly CancellationToken Token = CancellationToken.None;
    private static readonly DateTimeOffset Cutoff = new(2026, 1, 10, 0, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task RunAsync_VerifiedNativeParents_RetainsProofsAndReplaysAfterRestart()
    {
        await using var source = SqliteTestDatabase.Create(nameof(AggregationWorkflowTests));
        await using var destination = SqliteTestDatabase.Create(nameof(AggregationWorkflowTests));
        var parents = await SeedAsync(source.ConnectionString);
        var store = new SqliteAggregationStore(destination.ConnectionString);
        await store.InitializeAsync(Token);
        await store.InitializeAsync(Token);
        var options = Options();
        var runner = Runner(source.ConnectionString, store, options);
        var request = Request(options, parents);

        var result = await runner.RunAsync(request, Token);
        var replay = await Runner(source.ConnectionString, new SqliteAggregationStore(destination.ConnectionString), options).RunAsync(request, Token);
        var retained = await store.ReadAsync(request.Context.RequestKey, Token);

        Assert.Multiple(() =>
        {
            Assert.That(JsonSerializer.Serialize(replay), Is.EqualTo(JsonSerializer.Serialize(result)));
            Assert.That(retained!.Parents.Select(parent => parent.Result.Id), Is.EquivalentTo(parents.Select(parent => parent.Id)));
            Assert.That(result.ParentResultIds, Is.EquivalentTo(parents.Select(parent => parent.Id)));
            Assert.That(result.Context.Inputs.All(input => input.Family == "agent-result"), Is.True);
            Assert.That(result.Status, Is.EqualTo("partial"));
            Assert.That(JsonSerializer.Deserialize<AggregationResult>(result.PayloadJson)!.Parameters[0].TrendShift, Is.EqualTo(100));
        });
        var retainedPolicy = JsonSerializer.Deserialize<AggregationResult>(retained!.Result.PayloadJson)!.ScoringPolicy;
        Assert.That(retainedPolicy, Is.Not.Null, "Recomputing historical scores requires the retained normalization policy, not just its hash.");
        Assert.That(ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(retainedPolicy)), Is.EqualTo(result.Context.ConfigurationHash));
        await store.SaveAsync(retained! with { Result = result with { RecordedAtUtc = result.RecordedAtUtc.AddSeconds(1) } }, Token);
        Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunAsync(request with { BaselineResultIds = [] }, Token));
        Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(retained! with { Result = result with { PayloadJson = "{}" } }, Token));
        Assert.That(await store.ReadAsync("absent", Token), Is.Null);

        // The aggregation database retains the complete lineage independently of source availability.
        var restarted = await new SqliteAggregationStore(destination.ConnectionString).ReadAsync(request.Context.RequestKey, Token);
        Assert.That(restarted!.Parents.All(parent => parent.Snapshot.Context.Inputs.Length == 1), Is.True);
    }

    [Test]
    public async Task RunAsync_InvalidPoliciesParentsAndTemporalWindows_RejectsWithoutPersisting()
    {
        await using var source = SqliteTestDatabase.Create(nameof(AggregationWorkflowTests));
        await using var destination = SqliteTestDatabase.Create(nameof(AggregationWorkflowTests));
        var parents = await SeedAsync(source.ConnectionString);
        var store = new SqliteAggregationStore(destination.ConnectionString);
        await store.InitializeAsync(Token);
        var options = Options();
        var runner = Runner(source.ConnectionString, store, options);
        var request = Request(options, parents);

        Assert.Multiple(() =>
        {
            Assert.ThrowsAsync<KeyNotFoundException>(() => runner.RunAsync(request with { ResultIds = ["absent"] }, Token));
            Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(request with { ResultIds = [parents[0].Id, parents[0].Id] }, Token));
            Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(request with { BaselineResultIds = [parents[0].Id] }, Token));
            Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(request with { ResultIds = [] }, Token));
            Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(request with { Context = request.Context with { ConfigurationHash = new string('B', 64) } }, Token));
            Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(request with { Context = request.Context with { AlgorithmVersion = "unknown" } }, Token));
            Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(request with { Context = request.Context with { AsOfUtc = DateTimeOffset.UtcNow.AddDays(1) } }, Token));
            Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(request with { Context = request.Context with { Inputs = parents[0].Context.Inputs } }, Token));
            Assert.ThrowsAsync<ArgumentException>(() => runner.RunAsync(request with { Context = request.Context with { Horizon = 99 } }, Token));
        });
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.ThrowsAsync<OperationCanceledException>(() => runner.RunAsync(request, canceled.Token));
        Assert.That(await store.ReadAsync(request.Context.RequestKey, Token), Is.Null);
    }

    [Test]
    public async Task Controller_ManualEnablement_ReturnsConfigurationResultsAndValidationErrors()
    {
        await using var source = SqliteTestDatabase.Create(nameof(AggregationWorkflowTests));
        await using var destination = SqliteTestDatabase.Create(nameof(AggregationWorkflowTests));
        var parents = await SeedAsync(source.ConnectionString);
        var store = new SqliteAggregationStore(destination.ConnectionString);
        await store.InitializeAsync(Token);
        var options = Options();
        var runner = Runner(source.ConnectionString, store, options);
        var request = Request(options, parents);
        var disabled = new AggregationController(runner, store, new ConfigurationBuilder().Build());
        var enabled = new AggregationController(runner, store, new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Agents:Aggregation:Enabled"] = "true" }).Build());

        Assert.That(disabled.Configuration(), Is.TypeOf<OkObjectResult>());
        Assert.That(await disabled.RunAsync(request, Token), Is.TypeOf<ConflictObjectResult>());
        Assert.That(await enabled.ReadAsync("absent", Token), Is.TypeOf<NotFoundResult>());
        Assert.That(await enabled.RunAsync(request, Token), Is.TypeOf<OkObjectResult>());
        Assert.That(await enabled.ReadAsync(request.Context.RequestKey, Token), Is.TypeOf<OkObjectResult>());
        Assert.That(await enabled.RunAsync(request with { BaselineResultIds = [] }, Token), Is.TypeOf<ConflictObjectResult>());
        Assert.That(await enabled.RunAsync(request with { ResultIds = ["absent"] }, Token), Is.TypeOf<UnprocessableEntityObjectResult>());
    }

    [Test]
    public async Task SaveAsync_ImmutableAndChecksummedLineage_RejectsTampering()
    {
        await using var source = SqliteTestDatabase.Create(nameof(AggregationWorkflowTests));
        await using var destination = SqliteTestDatabase.Create(nameof(AggregationWorkflowTests));
        var parents = await SeedAsync(source.ConnectionString);
        var store = new SqliteAggregationStore(destination.ConnectionString);
        await store.InitializeAsync(Token);
        var options = Options();
        var request = Request(options, parents);
        await Runner(source.ConnectionString, store, options).RunAsync(request, Token);
        var stored = (await store.ReadAsync(request.Context.RequestKey, Token))!;

        Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(stored with { Parents = [] }, Token));
        var unrelatedProof = stored.Result.Context.Inputs[0] with { VersionId = "unretained-parent" };
        var extraProof = stored.Result with { Context = stored.Result.Context with { Inputs = stored.Result.Context.Inputs.Append(unrelatedProof).ToArray() } };
        Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(stored with { Result = extraProof }, Token));
        var forged = stored.Parents.Select(parent => parent with { Snapshot = parent.Snapshot with { ContentHash = new string('B', 64) } }).ToArray();
        Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync(stored with { Parents = forged }, Token));
        await using var db = new SqliteConnection(destination.ConnectionString);
        await db.OpenAsync(Token);
        await using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM aggregation_results";
        Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync(Token));
        command.CommandText = "UPDATE aggregation_results SET payload_json='{}'";
        Assert.ThrowsAsync<SqliteException>(async () => await command.ExecuteNonQueryAsync(Token));
        command.CommandText = "DROP TRIGGER immutable_aggregation_update; UPDATE aggregation_results SET content_hash=$hash";
        command.Parameters.AddWithValue("$hash", new string('B', 64));
        await command.ExecuteNonQueryAsync(Token);
        Assert.ThrowsAsync<InvalidDataException>(() => store.ReadAsync(request.Context.RequestKey, Token));
    }

    private static AggregationOptions Options() => new() { Parameters = [new("Macro", "shock", "percentage_points", 0, 1)] };

    private static AggregationRequest Request(AggregationOptions options, AgentResultEnvelope[] parents) => new(
        new("aggregation-workflow", Cutoff, 5, "days", "StrictObservedAsOf", "native-source-v1", ["FEDFUNDS"], [],
            ParameterScorer.Version, ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(options))),
        [parents[0].Id], parents.Skip(1).Select(parent => parent.Id).ToArray());

    private static VerifiedAggregationRunner Runner(string source, SqliteAggregationStore store, AggregationOptions options) =>
        new(new SqliteAgentContractStore(source), new SqliteInputSnapshotStore(source), store, options);

    private static async Task<AgentResultEnvelope[]> SeedAsync(string connection)
    {
        var macro = new SqliteMacroSourceStore(connection, new EvidenceTestClock(Cutoff.AddDays(-5)));
        await macro.InitializeAsync(Token);
        await macro.SaveAsync("FEDFUNDS", new(2025, 12, 1), 5, Cutoff.AddDays(-6), "ALFRED-vintage", Token);
        var row = (await macro.ReadVintagesAsync("FEDFUNDS", Cutoff, "StrictObservedAsOf", Token)).Single();
        var snapshots = new SqliteInputSnapshotStore(connection);
        await snapshots.InitializeAsync(Token);
        var contracts = new SqliteAgentContractStore(connection);
        var parents = new List<AgentResultEnvelope>();
        foreach (var daysAgo in new[] { 0, 1, 2 })
        {
            var context = new AnalysisContext("macro-" + daysAgo, Cutoff.AddDays(-daysAgo), 5, "days", "StrictObservedAsOf", "native-source-v1",
                ["FEDFUNDS"], [new("macro", row.VersionId, ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(row)), row.AvailableAtUtc)], "fixture-v1", new string('A', 64));
            await snapshots.FreezeAsync(context, Token);
            var result = new AgentResultEnvelope("Macro:" + daysAgo, "Macro", context, "complete", "Macro/2",
                JsonSerializer.Serialize(new { Metrics = new[] { new AnalysisMetric("shock", daysAgo == 0 ? -0.5 : 0.5, "percentage_points", "fixture") } }),
                Cutoff.AddHours(1), [], []);
            await contracts.SaveResultAsync(result, Token);
            parents.Add(result);
        }
        return parents.ToArray();
    }
}
