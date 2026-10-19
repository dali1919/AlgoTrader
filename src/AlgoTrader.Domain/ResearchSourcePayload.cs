namespace AlgoTrader.Domain;

public sealed record ResearchSourcePayload(AnalysisDataReference Reference, string PayloadJson);
