namespace AlgoTrader.Domain;

public sealed record AnalysisContext(string RequestKey, DateTimeOffset AsOfUtc, int Horizon, string HorizonUnit,
    string TemporalMode, string TemporalPolicyVersion, string[] Scope, AnalysisDataReference[] Inputs,
    string AlgorithmVersion, string ConfigurationHash);
