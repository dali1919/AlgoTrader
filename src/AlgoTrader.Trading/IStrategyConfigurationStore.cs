namespace AlgoTrader.Trading;

public interface IStrategyConfigurationStore
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<SavedStrategyConfiguration?> LoadAsync(string id, CancellationToken cancellationToken = default);
    Task SaveAsync(string id, StrategyEngineSettings settings, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> ListAsync(CancellationToken cancellationToken = default);
}
