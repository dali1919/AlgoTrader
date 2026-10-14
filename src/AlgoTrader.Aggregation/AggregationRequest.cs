using AlgoTrader.Domain;

namespace AlgoTrader.Aggregation;

public sealed record AggregationRequest(AnalysisContext Context, string[] ResultIds, string[]? BaselineResultIds = null);
