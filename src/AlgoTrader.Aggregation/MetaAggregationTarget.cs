namespace AlgoTrader.Aggregation;

public sealed record MetaAggregationTarget(string TargetId, int HorizonSessions, string Currency, string[] ClassOrder);
