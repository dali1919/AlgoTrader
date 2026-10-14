using AlgoTrader.Application.Ports;
using AlgoTrader.Persistence;

namespace AlgoTrader.Persistence.Equity;

public sealed class EquityPersistence(ISpecialistPersistenceProvider provider)
{
    public ICorporateReportStore Store { get; } = provider.Resolve<ICorporateReportStore>(PersistenceDomain.Equity);
    public IAgentContractStore Results { get; } = provider.Resolve<IAgentContractStore>(PersistenceDomain.Equity);
    public IInputSnapshotStore Snapshots { get; } = provider.Resolve<IInputSnapshotStore>(PersistenceDomain.Equity);
    public INativeSourceVersionReader Sources { get; } = provider.Resolve<INativeSourceVersionReader>(PersistenceDomain.Equity);
}
