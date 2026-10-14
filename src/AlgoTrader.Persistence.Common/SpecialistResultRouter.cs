using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Persistence;

public sealed class SpecialistResultRouter(ISpecialistPersistenceProvider provider) : IAgentContractStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) => provider.InitializeAsync(cancellationToken);

    public Task SaveContextAsync(AnalysisContext context, CancellationToken cancellationToken) =>
        provider.Resolve<IAgentContractStore>(PersistenceScope.ForContext(context)).SaveContextAsync(context, cancellationToken);

    public Task SaveResultAsync(AgentResultEnvelope result, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<PersistenceDomain>(result.Agent, out var domain) || !Enum.IsDefined(domain))
        {
            throw new ArgumentException("Unknown specialist result domain.");
        }
        return provider.Resolve<IAgentContractStore>(domain).SaveResultAsync(result, cancellationToken);
    }

    public async Task<AgentResultEnvelope?> GetResultAsync(string id, CancellationToken cancellationToken)
    {
        AgentResultEnvelope? found = null;
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            var result = await provider.Resolve<IAgentContractStore>(domain).GetResultAsync(id, cancellationToken);
            if (result is not null)
            {
                if (found is not null)
                {
                    throw new InvalidOperationException("Result ID is ambiguous across specialists.");
                }
                found = result;
            }
        }
        return found;
    }
}
