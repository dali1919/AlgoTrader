namespace AlgoTrader.Domain;

public sealed record AnalysisDocumentSource(string VersionId, string SourceUrl, string ContentHash, DateTimeOffset AvailableAtUtc, string Text);
