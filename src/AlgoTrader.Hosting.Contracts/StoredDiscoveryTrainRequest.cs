using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public sealed record StoredDiscoveryTrainRequest(
    string[] Symbols,
    DateOnly From,
    DateTimeOffset Cutoff,
    LearningSettings? Settings = null,
    int MaximumDocuments = 10000,
    bool AllowIncompleteCoverage = false,
    string MarketTemporalMode = "StrictObservedAsOf",
    DateTimeOffset? MarketKnownByUtc = null,
    bool RequireQualifiedReferences = false);
