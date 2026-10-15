using AlgoTrader.Application.Ports;

namespace AlgoTrader.Persistence;

public interface IInputSnapshotStoreFactory
{
    // The selected backend retains atomic workflow/snapshot writes and immutable replay.
    IInputSnapshotStore Create(IAnalysisInputVerifier verifier);
}
