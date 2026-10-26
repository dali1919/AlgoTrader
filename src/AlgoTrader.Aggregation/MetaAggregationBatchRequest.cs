namespace AlgoTrader.Aggregation;

public sealed record MetaAggregationBatchRequest(string Symbol, MetaAggregationHorizonRequest[] Horizons);
