using AlgoTrader.Application.Ports;
using AlgoTrader.Persistence;

namespace AlgoTrader.Persistence.Risk;

public sealed class RiskPersistence(ISpecialistPersistenceProvider provider)
{
    public IAgentContractStore Results { get; } = provider.Resolve<IAgentContractStore>(PersistenceDomain.Risk);
    public IInputSnapshotStore Snapshots { get; } = provider.Resolve<IInputSnapshotStore>(PersistenceDomain.Risk);
    public INativeSourceVersionReader Sources { get; } = provider.Resolve<INativeSourceVersionReader>(PersistenceDomain.Risk);
}
