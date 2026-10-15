namespace AlgoTrader.Trading;

public interface ITradingStoreInitializer
{
    Task InitializeAsync(CancellationToken cancellationToken);
}
