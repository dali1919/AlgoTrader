using AlgoTrader.Application.Ports;
using AlgoTrader.Persistence;

namespace AlgoTrader.Persistence.Equity;

public sealed class EquityPersistence(ISpecialistPersistenceProvider provider, INativeSourceVersionReader? sources = null, IInputSnapshotStore? snapshots = null)
{
    public ICorporateReportStore Store { get; } = provider.Resolve<ICorporateReportStore>(PersistenceDomain.Equity);
    public IAgentContractStore Results { get; } = provider.Resolve<IAgentContractStore>(PersistenceDomain.Equity);
    public IInputSnapshotStore Snapshots { get; } = snapshots ?? provider.Resolve<IInputSnapshotStore>(PersistenceDomain.Equity);
    public INativeSourceVersionReader Sources { get; } = sources ?? provider.Resolve<INativeSourceVersionReader>(PersistenceDomain.Equity);
}
