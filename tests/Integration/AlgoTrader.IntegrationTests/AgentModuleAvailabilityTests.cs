using AlgoTrader.Host;
using Microsoft.Extensions.Configuration;

namespace AlgoTrader.IntegrationTests;

public sealed class AgentModuleAvailabilityTests
{
    [TestCase("Macro")]
    [TestCase("Equity")]
    [TestCase("News")]
    [TestCase("Risk")]
    [TestCase("Aggregation")]
    public void AgentModuleCatalog_RegisteredImplementation_EnablesOnlyExplicitlyConfiguredModule(string agent)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Agents:" + agent + ":Enabled"] = "true"
        }).Build();

        var catalog = new AgentModuleCatalog(configuration, [agent]);

        Assert.That(catalog.Modules.Single(module => module.Name == agent).Enabled, Is.True);
        Assert.That(catalog.Modules.Single(module => module.Name == agent).PayloadSchema, Is.EqualTo(agent + "/2"));
        Assert.That(catalog.Modules.Where(module => module.Name != agent).All(module => !module.Enabled), Is.True);
        Assert.Throws<InvalidOperationException>(() => new AgentModuleCatalog(configuration, []));
        Assert.Throws<ArgumentException>(() => new AgentModuleCatalog(configuration, ["Unknown"]));
    }
}
