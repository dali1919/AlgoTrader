using AlgoTrader.Domain;
using AlgoTrader.Infrastructure;
using AlgoTrader.News;
using AlgoTrader.Risk;
using AlgoTrader.Testing;

namespace AlgoTrader.IntegrationTests;

public sealed class NewsRiskPolicyTests
{
    [Test]
    public void RunAsync_UnsupportedNativePolicy_RejectsBeforeAnySourceOrSnapshotLookup()
    {
        var connection = "Data Source=not-created.sqlite;Mode=ReadOnly";
        var reader = new SqliteNativeSourceVersionReader(connection);
        var snapshots = new SqliteInputSnapshotStore(connection);
        var contracts = new SqliteAgentContractStore(connection);
        var options = new RiskCalculationOptions();
        var risk = new VerifiedRiskAgent(reader, snapshots, contracts, options, new SqliteRiskFeatureStore(connection));
        var context = new AnalysisContext("policy", DateTimeOffset.UtcNow, 5, "days", "StrictObservedAsOf", "native-source-v99", ["SPY"], [], RiskCalculator.Version,
            AlgoTrader.DocumentProcessing.ContentFingerprint.ComputeSha256Hex(System.Text.Json.JsonSerializer.Serialize(options)));
        var model = new OfflineNewsEvidenceModel();
        var newsOptions = new NewsAgentOptions();
        var news = new VerifiedNewsAgent(reader, snapshots, contracts, model, new MonthlyDocumentQuota(connection, new()), new SqliteNewsModelCache(connection), newsOptions);

        var riskFailure = Assert.ThrowsAsync<ArgumentException>(() => risk.RunAsync(context, CancellationToken.None));
        var newsFailure = Assert.ThrowsAsync<ArgumentException>(() => news.RunAsync(context with { AlgorithmVersion = NewsAgentConfiguration.AlgorithmVersion,
            ConfigurationHash = NewsAgentConfiguration.Hash(newsOptions, model.Version) }, CancellationToken.None));

        Assert.That(riskFailure!.Message, Does.Contain("Risk request differs"));
        Assert.That(newsFailure!.Message, Does.Contain("News request differs"));
    }
}
