using AlgoTrader.Domain;

namespace AlgoTrader.Aggregation;

public sealed record AggregationResult(string[] ResultIds, string[] Conflicts, string[] MissingAgents, string Summary);
