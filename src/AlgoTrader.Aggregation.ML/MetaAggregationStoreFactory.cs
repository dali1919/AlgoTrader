using AlgoTrader.MachineLearning;
using AlgoTrader.Aggregation;

namespace AlgoTrader.Aggregation.ML;

public sealed class MetaAggregationStoreFactory(Func<string, IMlResearchStore> factory)
{
    public IMlResearchStore Create(string targetId)
    {
        if (string.IsNullOrWhiteSpace(targetId) || targetId.Length > 128)
        {
            throw new ArgumentException("A bounded explicit target identity is required.");
        }
        return factory(targetId);
    }
}
