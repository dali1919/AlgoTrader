namespace AlgoTrader.MachineLearning;

public sealed record MlTargetDefinition(string Kind, int HorizonSessions, double Threshold, string? BenchmarkSymbol,
    double AssetCostBps, double BenchmarkCostBps, string Currency, string PriceConvention)
{
    // Target identity is shared across engines; feature schemas and random seeds are model metadata.
    public string Id => MlContentIdentity.Compute(new
    {
        Kind,
        HorizonSessions,
        Threshold,
        BenchmarkSymbol,
        AssetCostBps,
        BenchmarkCostBps,
        Currency,
        PriceConvention
    });
}
