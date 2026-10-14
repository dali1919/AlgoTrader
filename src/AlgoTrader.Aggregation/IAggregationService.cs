using AlgoTrader.Domain;

namespace AlgoTrader.Aggregation;

public interface IAggregationService
{
    Task<AggregationResult> AggregateAsync(AnalysisContext context, AgentResultEnvelope[] results, CancellationToken cancellationToken);
}
