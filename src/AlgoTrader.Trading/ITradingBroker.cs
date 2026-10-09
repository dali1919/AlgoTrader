namespace AlgoTrader.Trading;
public interface ITradingBroker
{
    Task<BrokerFill> SubmitAsync(BrokerOrder order, CancellationToken ct = default);
    IReadOnlyDictionary<string, double> Positions
    {
        get;
    }

    double Cash
    {
        get;
    }
}
