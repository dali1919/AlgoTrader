using AlgoTrader.Application.Ports;
using AlgoTrader.Persistence;

namespace AlgoTrader.Persistence.Macro;

public sealed class MacroPersistence(ISpecialistPersistenceProvider provider)
{
    public IMacroSourceStore Store { get; } = provider.Resolve<IMacroSourceStore>(PersistenceDomain.Macro);
    public IAgentContractStore Results { get; } = provider.Resolve<IAgentContractStore>(PersistenceDomain.Macro);
    public IInputSnapshotStore Snapshots { get; } = provider.Resolve<IInputSnapshotStore>(PersistenceDomain.Macro);
    public INativeSourceVersionReader Sources { get; } = provider.Resolve<INativeSourceVersionReader>(PersistenceDomain.Macro);
}
