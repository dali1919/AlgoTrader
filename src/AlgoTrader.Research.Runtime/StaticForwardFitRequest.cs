using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public sealed record StaticForwardFitRequest(StaticForwardObservation[] Observations,
    Dictionary<string, DateTimeOffset> KnowledgeLimits, DateTimeOffset TrainingAsOf,
    StaticForwardOptions Options, StaticForwardValidationEvidence? ValidationEvidence = null);
