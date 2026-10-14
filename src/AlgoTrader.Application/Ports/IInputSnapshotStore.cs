using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IInputSnapshotStore
{
    Task<VerifiedInputSnapshot> FreezeAsync(AnalysisContext context, CancellationToken cancellationToken);
    Task<VerifiedInputSnapshot?> ReadAsync(string id, CancellationToken cancellationToken);
}
