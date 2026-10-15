namespace AlgoTrader.Trading;

public interface ITradingPersistence
{
    IOrderStore Orders
    {
        get;
    }
    IOrderOutboxStore Outbox
    {
        get;
    }
    ITradingStoreInitializer Initializer
    {
        get;
    }
    Task<bool> CanConnectAsync(CancellationToken cancellationToken);
}
