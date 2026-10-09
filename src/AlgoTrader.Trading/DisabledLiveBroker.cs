namespace AlgoTrader.Trading;

// Live broker intentionally fail-closed until a specific licensed adapter is implemented and audited.
public sealed class DisabledLiveBroker : ITradingBroker
{
    public double Cash => 0;
    public IReadOnlyDictionary<string, double> Positions => new Dictionary<string, double>();

    public Task<BrokerFill> SubmitAsync(BrokerOrder order, CancellationToken cancellationToken = default) => throw new NotSupportedException("Live trading is disabled: no audited broker integration is configured.");
}
