namespace AlgoTrader.Host;

public interface INewsCandidateStore
{
    Task<IReadOnlyList<AlgoTrader.HostV6.NewsCandidate>> ReadAsync(int requestedLimit, CancellationToken cancellationToken);
}
