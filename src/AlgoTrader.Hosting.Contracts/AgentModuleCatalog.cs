using AlgoTrader.Domain;

namespace AlgoTrader.Host;

public sealed class AgentModuleCatalog
{
    public AgentModuleCatalog(IConfiguration configuration, IEnumerable<string>? availableImplementations = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var available = new HashSet<string>(availableImplementations ?? [], StringComparer.Ordinal);
        if (available.Any(name => name is not ("Macro" or "Equity" or "News" or "Risk" or "Aggregation")))
        {
            throw new ArgumentException("An implementation name is not a supported specialist.", nameof(availableImplementations));
        }
        AgentModuleDescriptor[] modules =
        [
            new("Macro", typeof(AlgoTrader.Macro.IMacroAgent).FullName!, "Macro/1", false),
            new("Equity", typeof(AlgoTrader.Equity.IEquityAgent).FullName!, "Equity/1", false),
            new("News", typeof(AlgoTrader.News.INewsAgent).FullName!, "News/1", false),
            new("Risk", typeof(AlgoTrader.Risk.IRiskAgent).FullName!, "Risk/1", false),
            new("Aggregation", typeof(AlgoTrader.Aggregation.IAggregationService).FullName!, "Aggregation/1", false)
        ];
        for (var index = 0; index < modules.Length; index++)
        {
            var module = modules[index];
            var enabled = configuration.GetValue<bool>("Agents:" + module.Name + ":Enabled");
            if (enabled && !available.Contains(module.Name))
            {
                throw new InvalidOperationException(module.Name + " cannot be enabled until its analytical implementation is available.");
            }
            if (available.Contains(module.Name))
            {
                modules[index] = module with
                {
                    PayloadSchema = module.Name + "/2",
                    Enabled = enabled
                };
            }
        }
        Modules = Array.AsReadOnly(modules);
    }

    public IReadOnlyList<AgentModuleDescriptor> Modules
    {
        get;
    }
}
