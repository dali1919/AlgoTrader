namespace AlgoTrader.Domain;

public sealed record StoredAggregation(string RequestHash, AgentResultEnvelope Result, AggregationParentSnapshot[] Parents);
