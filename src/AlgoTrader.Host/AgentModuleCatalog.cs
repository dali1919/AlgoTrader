using AlgoTrader.Domain;

namespace AlgoTrader.Host;

public sealed class AgentModuleCatalog
{
    public AgentModuleCatalog(IConfiguration configuration, IEnumerable<string>? availableImplementations = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        _ = availableImplementations;
        AgentModuleDescriptor[] modules =
        [
            new("Macro", typeof(AlgoTrader.Macro.IMacroAgent).FullName!, "Macro/1", false),
            new("Equity", typeof(AlgoTrader.Equity.IEquityAgent).FullName!, "Equity/1", false),
            new("News", typeof(AlgoTrader.News.INewsAgent).FullName!, "News/1", false),
            new("Risk", typeof(AlgoTrader.Risk.IRiskAgent).FullName!, "Risk/1", false),
            new("Aggregation", typeof(AlgoTrader.Aggregation.IAggregationService).FullName!, "Aggregation/1", false)
        ];
        foreach (var module in modules)
        {
            if (configuration.GetValue<bool>("Agents:" + module.Name + ":Enabled"))
            {
                throw new InvalidOperationException(module.Name + " cannot be enabled until its analytical implementation is available.");
            }
        }
        Modules = Array.AsReadOnly(modules);
    }

    public IReadOnlyList<AgentModuleDescriptor> Modules
    {
        get;
    }
}
