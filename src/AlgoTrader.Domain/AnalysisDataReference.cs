namespace AlgoTrader.Domain;

public sealed record AnalysisDataReference(string Family, string VersionId, string ContentHash, DateTimeOffset AvailableAtUtc);
