namespace AlgoTrader.Domain;

public sealed record NativeSourceEnvelope<T>(T Source, AnalysisDataReference Reference);
