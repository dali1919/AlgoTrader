namespace AlgoTrader.MarketData;

public sealed record MarketHistoryClearResult(
    int MarketBarsDeleted,
    int HistoricalBarsDeleted)
{
    public string OperationId { get; } = Guid.NewGuid().ToString("N");

    public string Scope => "MarketHistory";

    public string RetentionImpact => "Deletes canonical market bars, native market revisions, historical market bars and provider probe state. Restore retained research inputs from a verified snapshot before reproducing dependent research. Other specialist evidence is outside this scope.";
}

