namespace AlgoTrader.Aggregation;

public sealed record MetaAggregationOptions
{
    public bool Enabled
    {
        get; init;
    }
    public bool AllowHistoricalContextModels
    {
        get; init;
    }
    public int MaximumSnapshotAgeDays { get; init; } = 1;

    public void Validate()
    {
        if (MaximumSnapshotAgeDays is < 1 or > 30)
        {
            throw new ArgumentException("The aggregation feature freshness limit must be between one and thirty days.");
        }
    }
}
