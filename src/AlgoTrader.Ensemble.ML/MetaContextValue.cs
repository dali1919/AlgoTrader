namespace AlgoTrader.Ensemble.ML;

public sealed record MetaContextValue(string Name, string Unit, double Value, DateTimeOffset AvailableAt,
    DateTimeOffset ObservedAt, string SourceId, string? SourceTargetId = null, int? SourceHorizonSessions = null);
