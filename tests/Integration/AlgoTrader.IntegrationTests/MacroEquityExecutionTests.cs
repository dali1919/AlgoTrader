using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.DocumentProcessing;
using AlgoTrader.Infrastructure;
using AlgoTrader.Macro;
using AlgoTrader.Equity;
using AlgoTrader.Testing;
namespace AlgoTrader.IntegrationTests;
public sealed class MacroEquityExecutionTests
{
    [Test]
    public async Task RunAsync_FrozenMacroCorrection_PersistsTypedResultAndReplaysAcrossRestart()
    {
        await using var database = SqliteTestDatabase.Create(nameof(MacroEquityExecutionTests));
        var native = new SqliteMacroSourceStore(database.ConnectionString);
        await native.InitializeAsync(CancellationToken.None);
        var published = new DateTimeOffset(2024, 2, 1, 0, 0, 0, TimeSpan.Zero);
        await native.SaveAsync("FEDFUNDS", new(2023, 12, 1), 5, published, "ALFRED-vintage", CancellationToken.None);
        await native.SaveAsync("FEDFUNDS", new(2024, 1, 1), 5.5, published, "ALFRED-vintage", CancellationToken.None);
        var original = await native.ReadVintagesAsync("FEDFUNDS", DateTimeOffset.UtcNow, "StrictObservedAsOf", CancellationToken.None);
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);
        var contracts = new SqliteAgentContractStore(database.ConnectionString);
        await contracts.InitializeAsync(CancellationToken.None);
        var context = new AnalysisContext("macro-c", DateTimeOffset.UtcNow, 1, "months", "StrictObservedAsOf", "native-source-v1",
            ["FEDFUNDS"], original.Select(x => new AnalysisDataReference("macro", x.VersionId,
                ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(x)), x.AvailableAtUtc)).ToArray(),
            MacroEquityAnalysisProfile.MacroVersion, MacroEquityAnalysisProfile.MacroConfigurationHash);
        await native.SaveAsync("FEDFUNDS", new(2024, 1, 1), 99, published.AddDays(1), "ALFRED-vintage", CancellationToken.None);

        var result = await Runner(database.ConnectionString, snapshots, contracts).RunAsync("Macro", context, CancellationToken.None);
        var replay = await Runner(database.ConnectionString, new SqliteInputSnapshotStore(database.ConnectionString),
            new SqliteAgentContractStore(database.ConnectionString)).RunAsync("Macro", context, CancellationToken.None);

        var payload = JsonSerializer.Deserialize<MacroResult>(result.PayloadJson)!;
        Assert.That(payload.Regime, Is.EqualTo("tightening"));
        Assert.That(payload.Metrics.Single(x => x.Name == "FEDFUNDS.level").Value, Is.EqualTo(5.5));
        Assert.That(result.PayloadSchema, Is.EqualTo("Macro/2"));
        Assert.That(JsonSerializer.Serialize(replay), Is.EqualTo(JsonSerializer.Serialize(result)));
        Assert.That((await contracts.GetResultAsync(result.Id, CancellationToken.None))!.PayloadJson, Is.EqualTo(result.PayloadJson));
        Assert.ThrowsAsync<InvalidOperationException>(() => Runner(database.ConnectionString, snapshots, contracts)
            .RunAsync("Macro", context with { ConfigurationHash = new string('B', 64) }, CancellationToken.None));
        Assert.ThrowsAsync<InvalidOperationException>(() => Runner(database.ConnectionString, snapshots, contracts, false)
            .RunAsync("Macro", context, CancellationToken.None));
        Assert.ThrowsAsync<ArgumentException>(() => Runner(database.ConnectionString, snapshots, contracts)
            .RunAsync("News", context, CancellationToken.None));
    }
    private static MacroEquityAnalysisRunner Runner(string connection, SqliteInputSnapshotStore snapshots,
        SqliteAgentContractStore contracts, bool enabled = true)
    {
        var reader = new SqliteNativeSourceVersionReader(connection);
        return new(snapshots, contracts, new DeterministicMacroAgent(new NativeMacroEvidenceReader(reader)),
            new DeterministicEquityAgent(new NativeEquityEvidenceReader(reader)), new(enabled, enabled));
    }
}
