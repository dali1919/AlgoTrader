using AlgoTrader.Application.Ports;
using AlgoTrader.Persistence;

namespace AlgoTrader.Persistence.Risk;

public sealed class RiskPersistence(ISpecialistPersistenceProvider provider, IInputSnapshotStore? snapshots = null)
{
    public IAgentContractStore Results { get; } = provider.Resolve<IAgentContractStore>(PersistenceDomain.Risk);
    public IInputSnapshotStore Snapshots { get; } = snapshots ?? provider.Resolve<IInputSnapshotStore>(PersistenceDomain.Risk);
    public INativeSourceVersionReader Sources { get; } = provider.Resolve<INativeSourceVersionReader>(PersistenceDomain.Risk);
}
