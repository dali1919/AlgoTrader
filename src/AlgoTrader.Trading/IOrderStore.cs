namespace AlgoTrader.Trading;

public interface IOrderStore
{
    // The order intent and its outbox event must commit or roll back together.
    Task<bool> InsertOrderIntentAsync(TradingOrder order, CancellationToken cancellationToken);
    Task<IReadOnlyList<TradingOrder>> RecentOrdersAsync(int take, CancellationToken cancellationToken);
}
