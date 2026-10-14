namespace AlgoTrader.Domain;

public sealed record FrozenDocumentEvidence(string DocumentVersionId, string SourceUrl, DateTimeOffset PublishedAt,
    DateTimeOffset AvailableAt, string ContentHash, string Excerpt);
