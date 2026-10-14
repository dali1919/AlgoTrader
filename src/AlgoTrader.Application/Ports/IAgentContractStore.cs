using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IAgentContractStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveContextAsync(AnalysisContext context, CancellationToken cancellationToken);
    Task SaveResultAsync(AgentResultEnvelope result, CancellationToken cancellationToken);
    Task<AgentResultEnvelope?> GetResultAsync(string id, CancellationToken cancellationToken);
}
