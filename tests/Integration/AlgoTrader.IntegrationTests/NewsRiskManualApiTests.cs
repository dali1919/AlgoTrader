using AlgoTrader.Host;
using AlgoTrader.Host.Controllers;
using AlgoTrader.Infrastructure;
using AlgoTrader.News;
using AlgoTrader.Risk;
using AlgoTrader.Testing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.IntegrationTests;

public sealed class NewsRiskManualApiTests
{
    [Test]
    public async Task RunAsync_DefaultConfiguration_DisablesBothModulesWithoutResolvingSourcesOrSpendingQuota()
    {
        await using var database = SqliteTestDatabase.Create(nameof(NewsRiskManualApiTests));
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        services.AddNewsRiskAgents(database.ConnectionString, configuration);
        Assert.That(services.Any(descriptor => descriptor.ServiceType.FullName == "Microsoft.Extensions.Hosting.IHostedService"), Is.False);
        var reader = new SqliteNativeSourceVersionReader(database.ConnectionString);
        var snapshots = new SqliteInputSnapshotStore(database.ConnectionString);
        var contracts = new SqliteAgentContractStore(database.ConnectionString);
        var cache = new SqliteNewsModelCache(database.ConnectionString);
        var quota = new MonthlyDocumentQuota(database.ConnectionString, new AlgoTrader.Application.DocumentFilterOptions());
        var news = new VerifiedNewsAgent(reader, snapshots, contracts, new OfflineNewsEvidenceModel(), quota, cache, new());
        var risk = new VerifiedRiskAgent(reader, snapshots, contracts, new RiskCalculationOptions(), new SqliteRiskFeatureStore(database.ConnectionString));
        var context = new AlgoTrader.Domain.AnalysisContext("disabled", DateTimeOffset.UtcNow, 5, "days", "StrictObservedAsOf", "native-source-v1", ["SPY"], [], "test", new string('A', 64));

        Assert.That(await new NewsAgentController(news, configuration).RunAsync(context, CancellationToken.None), Is.TypeOf<ConflictObjectResult>());
        Assert.That(await new RiskAgentController(risk, configuration).RunAsync(context, CancellationToken.None), Is.TypeOf<ConflictObjectResult>());
    }
}
