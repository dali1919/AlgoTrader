namespace AlgoTrader.Aggregation;

public sealed record MetaAggregationHorizonResult(string Name, int HorizonSessions, string Status,
    MetaAggregationForecast? Forecast, string? Reason);
