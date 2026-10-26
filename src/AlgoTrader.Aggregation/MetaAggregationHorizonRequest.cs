namespace AlgoTrader.Aggregation;

public sealed record MetaAggregationHorizonRequest(string Name, int HorizonSessions, string TargetId, string SnapshotId);
