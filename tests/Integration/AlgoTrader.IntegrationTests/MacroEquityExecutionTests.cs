using System.Text.Json;
using System.Net;
using AlgoTrader.Host;
using AlgoTrader.Host.Controllers;
using AlgoTrader.HostV6;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.AspNetCore.Mvc;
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
        Assert.ThrowsAsync<InvalidOperationException>(() => Runner(database.ConnectionString, snapshots, contracts)
            .RunAsync("Macro", context with { RequestKey = "unsupported-policy", TemporalPolicyVersion = "native-source-v2" }, CancellationToken.None));
    }
    [Test]
    public async Task RunAsync_OfficialAnnualFiling_PersistsEvidenceAndReportsUnsupportedValuation()
    {
        await using var database = SqliteTestDatabase.Create(nameof(MacroEquityExecutionTests));
        const string submissions = """
            {"cik":"0000320193","filings":{"recent":{"accessionNumber":["0000320193-24-000123"],"form":["10-K"],"filingDate":["2024-11-01"],"primaryDocument":["report.htm"],"acceptanceDateTime":["2024-11-01T20:00:00Z"],"reportDate":["2024-09-30"]}}}
            """;
        const string facts = """
            {"cik":320193,"facts":{"us-gaap":{
            "Revenues":{"units":{"USD":[{"val":100,"start":"2023-10-01","end":"2024-09-30","accn":"0000320193-24-000123","filed":"2024-11-01"}]}},
            "NetIncomeLoss":{"units":{"USD":[{"val":20,"start":"2023-10-01","end":"2024-09-30","accn":"0000320193-24-000123","filed":"2024-11-01"}]}},
            "WeightedAverageNumberOfDilutedSharesOutstanding":{"units":{"shares":[{"val":10,"start":"2023-10-01","end":"2024-09-30","accn":"0000320193-24-000123","filed":"2024-11-01"}]}}
            }}}
            """;
        using var http = new HttpClient(new SourceHttpResponseHandler(request => new(HttpStatusCode.OK)
        {
            Content = new StringContent(request.RequestUri!.AbsoluteUri.Contains("submissions/") ? submissions :
                request.RequestUri.AbsoluteUri.Contains("companyfacts/") ? facts : "<html><body><article>Full annual financial statement and report.</article></body></html>",
                System.Text.Encoding.UTF8, request.RequestUri.AbsoluteUri.EndsWith("json") ? "application/json" : "text/html")
        }));
        await new HistoricalDocumentAdapters(http, new SqliteDocumentCollectionStore(database.ConnectionString), NullLogger<HistoricalDocumentAdapters>.Instance).InitializeAsync(CancellationToken.None);
        await new SqliteCorporateReportStore(database.ConnectionString).InitializeAsync(CancellationToken.None);
        var imported = await new SecCorporateReportImporter(http, new SqliteSecReportPersistence(database.ConnectionString),
            new SecSourceOptions { ContactUserAgent = "AlgoTrader research@example.org" }).ImportAsync("0000320193", CancellationToken.None);
        var filing = imported.Reports.Single();
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        await snapshots.InitializeAsync(CancellationToken.None);
        var contracts = new SqliteAgentContractStore(database.ConnectionString);
        await contracts.InitializeAsync(CancellationToken.None);
        var context = new AnalysisContext("equity-c", DateTimeOffset.UtcNow, 1, "months", "StrictObservedAsOf", "native-source-v1",
            [filing.IssuerId], [new("filing", filing.Id, ContentFingerprint.ComputeSha256Hex(JsonSerializer.Serialize(filing)), filing.PublishedAtUtc)],
            MacroEquityAnalysisProfile.EquityVersion, MacroEquityAnalysisProfile.EquityConfigurationHash);
        var controller = new MacroEquityAnalysisController(Runner(database.ConnectionString, snapshots, contracts));

        var response = (OkObjectResult)await controller.RunEquityAsync(context, CancellationToken.None);

        var envelope = (AgentResultEnvelope)response.Value!;
        var result = JsonSerializer.Deserialize<EquityResult>(envelope.PayloadJson)!;
        Assert.That(envelope.Status, Is.EqualTo("partial"));
        Assert.That(envelope.PayloadSchema, Is.EqualTo("Equity/2"));
        Assert.That(result.Metrics.Single(x => x.Name == "net_margin").Value, Is.EqualTo(20));
        Assert.That(result.Metrics.Single(x => x.Name == "diluted_eps").Value, Is.EqualTo(2));
        Assert.That(result.Evidence!.Single(x => x.Metric == "net_margin").FilingVersionId, Is.EqualTo(filing.Id));
        Assert.That(controller.EquityProfile(), Is.TypeOf<OkObjectResult>());
        Assert.That(controller.MacroProfile(), Is.TypeOf<OkObjectResult>());
        Assert.That(await controller.RunMacroAsync(context, CancellationToken.None), Is.TypeOf<ConflictObjectResult>());
        Assert.That(await controller.RunEquityAsync(context with { RequestKey = "bad-equity", Inputs = [context.Inputs[0] with { VersionId = "missing" }] }, CancellationToken.None),
            Is.TypeOf<UnprocessableEntityObjectResult>());
        var disabled = new MacroEquityAnalysisController(Runner(database.ConnectionString, snapshots, contracts, false));
        Assert.That(await disabled.RunEquityAsync(context, CancellationToken.None), Is.TypeOf<ConflictObjectResult>());
        var services = new ServiceCollection();
        services.AddMacroEquityAnalysis(new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();
        Assert.That(provider.GetRequiredService<MacroEquityExecutionOptions>(), Is.EqualTo(new MacroEquityExecutionOptions()));
    }
    private static MacroEquityAnalysisRunner Runner(string connection, SqliteInputSnapshotStore snapshots,
        SqliteAgentContractStore contracts, bool enabled = true)
    {
        var reader = new SqliteNativeSourceVersionReader(connection);
        return new(snapshots, contracts, new DeterministicMacroAgent(new NativeMacroEvidenceReader(reader)),
            new DeterministicEquityAgent(new NativeEquityEvidenceReader(reader)), new(enabled, enabled));
    }
}
