namespace AlgoTrader.Trading;

public interface IPositionStateStore
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<PositionState?> LoadAsync(string portfolio, string symbol, CancellationToken cancellationToken = default);
    Task SaveAsync(string portfolio, PositionState state, CancellationToken cancellationToken = default);
}
