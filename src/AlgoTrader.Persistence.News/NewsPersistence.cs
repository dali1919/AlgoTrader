using AlgoTrader.Application.Ports;
using AlgoTrader.Persistence;

namespace AlgoTrader.Persistence.News;

public sealed class NewsPersistence(ISpecialistPersistenceProvider provider)
{
    public INewsSourceStore Store { get; } = provider.Resolve<INewsSourceStore>(PersistenceDomain.News);
    public IAgentContractStore Results { get; } = provider.Resolve<IAgentContractStore>(PersistenceDomain.News);
    public IInputSnapshotStore Snapshots { get; } = provider.Resolve<IInputSnapshotStore>(PersistenceDomain.News);
    public INativeSourceVersionReader Sources { get; } = provider.Resolve<INativeSourceVersionReader>(PersistenceDomain.News);
}
