namespace AlgoTrader.Domain;

public sealed record EventEvidenceValidation(string Id, string EventId, string Category, bool Occurred,
    DateTimeOffset ReviewedAt, DateTimeOffset RecordedAt, string Reviewer, string Method, string Rationale,
    FrozenDocumentEvidence[] Evidence);
