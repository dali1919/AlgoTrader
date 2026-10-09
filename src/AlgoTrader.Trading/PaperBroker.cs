namespace AlgoTrader.Trading;

public sealed record BrokerOrder(string ClientOrderId, string Symbol, string Side, double Quantity, double? LimitPrice = null);
public sealed record BrokerFill(string ClientOrderId, string Symbol, string Side, double Quantity, double Price, DateTimeOffset FilledAt);
public interface ITradingBroker
{
    Task<BrokerFill> SubmitAsync(BrokerOrder order, CancellationToken ct = default);
    IReadOnlyDictionary<string,double> Positions { get; }
    double Cash { get; }
}
// Deterministic paper broker; quote must be supplied from a trusted, time-appropriate feed.
public sealed class PaperTradingBroker(double startingCash, Func<string,double> priceSource) : ITradingBroker
{
    private readonly Dictionary<string,double> _positions = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,BrokerFill> _fills = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private double _cash = startingCash;
    public double Cash { get { lock (_gate) return _cash; } }
    public IReadOnlyDictionary<string,double> Positions { get { lock (_gate) return new Dictionary<string,double>(_positions); } }
    public Task<BrokerFill> SubmitAsync(BrokerOrder order, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_fills.TryGetValue(order.ClientOrderId, out var previous)) return Task.FromResult(previous);
            if (string.IsNullOrWhiteSpace(order.ClientOrderId) || string.IsNullOrWhiteSpace(order.Symbol) || !double.IsFinite(order.Quantity) || order.Quantity <= 0 || order.Side is not ("BUY" or "SELL")) throw new ArgumentException("Invalid order");
            var price = priceSource(order.Symbol);
            if (!double.IsFinite(price) || price <= 0) throw new InvalidOperationException("Invalid quote");
            if (order.LimitPrice is { } limit && (!double.IsFinite(limit) || limit <= 0)) throw new ArgumentException("Invalid limit");
            if (order.LimitPrice is { } l && (order.Side == "BUY" && price > l || order.Side == "SELL" && price < l)) throw new InvalidOperationException("Limit price not reached");
            if (order.Side == "BUY")
            {
                if (_cash + 1e-9 < price * order.Quantity) throw new InvalidOperationException("Insufficient cash");
                _cash -= price * order.Quantity; _positions[order.Symbol] = _positions.GetValueOrDefault(order.Symbol) + order.Quantity;
            }
            else
            {
                if (_positions.GetValueOrDefault(order.Symbol) + 1e-9 < order.Quantity) throw new InvalidOperationException("Short selling disabled");
                _cash += price * order.Quantity; _positions[order.Symbol] = Math.Max(0, _positions.GetValueOrDefault(order.Symbol) - order.Quantity);
            }
            var fill = new BrokerFill(order.ClientOrderId, order.Symbol, order.Side, order.Quantity, price, DateTimeOffset.UtcNow);
            _fills.Add(order.ClientOrderId, fill);
            return Task.FromResult(fill);
        }
    }
}

// Live broker intentionally fail-closed until a specific licensed adapter is implemented and audited.
public sealed class DisabledLiveBroker : ITradingBroker
{
    public double Cash => 0;
    public IReadOnlyDictionary<string,double> Positions => new Dictionary<string,double>();
    public Task<BrokerFill> SubmitAsync(BrokerOrder order, CancellationToken ct = default) => throw new NotSupportedException("Live trading is disabled: no audited broker integration is configured.");
}
