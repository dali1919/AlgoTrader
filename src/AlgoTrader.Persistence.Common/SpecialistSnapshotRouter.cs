using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Persistence;

public sealed class SpecialistSnapshotRouter(ISpecialistPersistenceProvider provider, IAnalysisInputVerifier? verifier = null) : IInputSnapshotStore
{
    private IInputSnapshotStore Store(PersistenceDomain domain) => verifier is null
        ? provider.Resolve<IInputSnapshotStore>(domain)
        : provider.Resolve<IInputSnapshotStoreFactory>(domain).Create(verifier);

    public Task<VerifiedInputSnapshot> FreezeAsync(AnalysisContext context, CancellationToken cancellationToken) =>
        Store(PersistenceScope.ForContext(context)).FreezeAsync(context, cancellationToken);

    public async Task<VerifiedInputSnapshot?> ReadAsync(string id, CancellationToken cancellationToken)
    {
        VerifiedInputSnapshot? found = null;
        foreach (var domain in Enum.GetValues<PersistenceDomain>())
        {
            var snapshot = await Store(domain).ReadAsync(id, cancellationToken);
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
