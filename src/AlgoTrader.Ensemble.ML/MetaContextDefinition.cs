namespace AlgoTrader.Ensemble.ML;

public sealed record MetaContextDefinition(string Name, string Unit, int MaximumAgeDays, string? SourceTargetId = null, int? SourceHorizonSessions = null);
