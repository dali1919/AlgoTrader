using AlgoTrader.Trading;

namespace AlgoTrader.IntegrationTests;

public sealed class ObservedOrderStore(IOrderStore inner) : IOrderStore
{
    public int Writes { get; private set; }
    public int Reads { get; private set; }

    public Task<bool> InsertOrderIntentAsync(TradingOrder order, CancellationToken cancellationToken)
    {
        Writes++;
        return inner.InsertOrderIntentAsync(order, cancellationToken);
    }

    public Task<IReadOnlyList<TradingOrder>> RecentOrdersAsync(int take, CancellationToken cancellationToken)
    {
        Reads++;
        return inner.RecentOrdersAsync(take, cancellationToken);
    }
}
