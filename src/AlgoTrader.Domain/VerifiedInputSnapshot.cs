namespace AlgoTrader.Domain;

public sealed record VerifiedInputSnapshot(string Id, AnalysisContext Context, string ContentHash, DateTimeOffset RecordedAtUtc);
