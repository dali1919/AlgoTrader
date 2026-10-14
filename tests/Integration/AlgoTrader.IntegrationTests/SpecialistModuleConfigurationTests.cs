using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Host;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;

namespace AlgoTrader.IntegrationTests;

public sealed class SpecialistModuleConfigurationTests
{
    [Test]
    public void AgentModuleCatalog_DefaultConfiguration_DeclaresFiveDisabledIndependentContracts()
    {
        var catalog = new AgentModuleCatalog(new ConfigurationBuilder().Build());

        Assert.That(catalog.Modules.Select(module => module.Name), Is.EquivalentTo(new[] { "Macro", "Equity", "News", "Risk", "Aggregation" }));
        Assert.That(catalog.Modules.All(module => !module.Enabled && module.PayloadSchema == module.Name + "/1"), Is.True);
        var response = (Microsoft.AspNetCore.Mvc.OkObjectResult)new AlgoTrader.Host.Controllers.AgentModulesController(catalog).Read();
        Assert.That(response.Value, Is.SameAs(catalog.Modules));
        object[] payloads = [new AlgoTrader.Macro.MacroResult("unknown", [], []), new AlgoTrader.Equity.EquityResult("SPY", [], []),
            new AlgoTrader.News.NewsResult([], [], [], []), new AlgoTrader.Risk.RiskResult(false, [], []),
            new AlgoTrader.Aggregation.AggregationResult([], [], ["Macro"], "No analysis has run")];
        Assert.That(payloads.Select(payload => JsonSerializer.Serialize(payload)).All(json => json.Length > 2), Is.True);
    }

    [TestCase("Macro")]
    [TestCase("Equity")]
    [TestCase("News")]
    [TestCase("Risk")]
    [TestCase("Aggregation")]
    public void AgentModuleCatalog_EnablingUnavailableImplementation_RejectsInsteadOfStartingFakeAnalysis(string agent)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Agents:" + agent + ":Enabled"] = "true"
        }).Build();

        Assert.Throws<InvalidOperationException>(() => new AgentModuleCatalog(configuration));
    }
}
