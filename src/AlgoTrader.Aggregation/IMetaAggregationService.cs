namespace AlgoTrader.Aggregation;

public interface IMetaAggregationService
{
    MetaAggregationOptions Settings
    {
        get;
    }
    object Configuration
    {
        get;
    }
    Task<MetaAggregationForecast> RunAsync(MetaAggregationRequest request, CancellationToken cancellationToken);
}
