using AlgoTrader.Domain;

namespace AlgoTrader.Host;

public sealed class AgentModuleCatalog
{
    public AgentModuleCatalog(IConfiguration configuration) { }
    public AgentModuleDescriptor[] Modules { get; } = [];
}
