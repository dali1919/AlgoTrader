namespace AlgoTrader.Domain;

public sealed record AggregationParentSnapshot(AgentResultEnvelope Result, VerifiedInputSnapshot Snapshot);
