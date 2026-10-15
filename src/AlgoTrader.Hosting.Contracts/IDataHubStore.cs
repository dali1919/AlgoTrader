namespace AlgoTrader.HostV6;

public interface IDataHubStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<int> PersistMacroAsync(IReadOnlyList<MacroDataObservation> observations, CancellationToken cancellationToken);
    Task<int> PersistNewsAsync(IReadOnlyList<NewsCandidate> candidates, CancellationToken cancellationToken);
}
