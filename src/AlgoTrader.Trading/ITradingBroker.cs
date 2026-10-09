namespace AlgoTrader.Trading;

public interface ITradingBroker
{
    Task<BrokerFill> SubmitAsync(BrokerOrder order, CancellationToken cancellationToken = default);
    IReadOnlyDictionary<string, double> Positions
    {
        get;
    }

    double Cash
    {
        get;
    }
}
