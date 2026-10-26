namespace AlgoTrader.Ensemble.ML;

public sealed record MetaCategoryValue(string Name, string[] Values, DateTimeOffset AvailableAt, DateTimeOffset ObservedAt, string SourceId);
