using AlgoTrader.Application.Ports;
using AlgoTrader.Persistence;

namespace AlgoTrader.Persistence.News;

public sealed class NewsPersistence(ISpecialistPersistenceProvider provider, INativeSourceVersionReader? sources = null, IInputSnapshotStore? snapshots = null)
{
    public INewsSourceStore Store { get; } = provider.Resolve<INewsSourceStore>(PersistenceDomain.News);
    public IAgentContractStore Results { get; } = provider.Resolve<IAgentContractStore>(PersistenceDomain.News);
    public IInputSnapshotStore Snapshots { get; } = snapshots ?? provider.Resolve<IInputSnapshotStore>(PersistenceDomain.News);
    public INativeSourceVersionReader Sources { get; } = sources ?? provider.Resolve<INativeSourceVersionReader>(PersistenceDomain.News);
}
