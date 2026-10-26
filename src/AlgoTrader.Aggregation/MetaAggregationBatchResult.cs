namespace AlgoTrader.Aggregation;

public sealed record MetaAggregationBatchResult(string Symbol, DateTimeOffset IssuedAt, MetaAggregationHorizonResult[] Horizons);
