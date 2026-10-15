namespace AlgoTrader.Trading;

public sealed record TradingOrder
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public string ClientOrderId { get; init; } = "";
    public string Symbol { get; init; } = "";
    public decimal Quantity
    {
        get; init;
    }
    public decimal? LimitPrice
    {
        get; init;
    }
    public string Side { get; init; } = "";
    public string Status { get; init; } = "Pending";
    public DateTime CreatedUtc { get; init; } = DateTime.UtcNow;
}
