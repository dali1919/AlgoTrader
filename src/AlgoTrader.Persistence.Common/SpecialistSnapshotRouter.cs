using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Persistence;

public sealed class SpecialistSnapshotRouter(ISpecialistPersistenceProvider provider) : IInputSnapshotStore
{
    public Task<VerifiedInputSnapshot> FreezeAsync(AnalysisContext context, CancellationToken cancellationToken) =>
        provider.Resolve<IInputSnapshotStore>(PersistenceScope.ForContext(context)).FreezeAsync(context, cancellationToken);

    public async Task<VerifiedInputSnapshot?> ReadAsync(string id, CancellationToken cancellationToken)
    {
        VerifiedInputSnapshot? found = null;
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            var snapshot = await provider.Resolve<IInputSnapshotStore>(domain).ReadAsync(id, cancellationToken);
            if (snapshot is not null)
            {
                if (found is not null && found.ContentHash != snapshot.ContentHash)
                {
                    throw new InvalidOperationException("Snapshot ID is ambiguous across specialists.");
                }
                found = snapshot;
            }
        }
        return found;
    }
}
