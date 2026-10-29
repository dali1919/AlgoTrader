namespace AlgoTrader.HostV6;

public sealed record NativeTechnicalPredictionRequest(string RequestId, string ModelArtifactId, string Symbol,
    DateTimeOffset From, DateTimeOffset DecisionAt, string TemporalMode = "StrictObservedAsOf");
