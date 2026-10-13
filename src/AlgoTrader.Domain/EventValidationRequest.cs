namespace AlgoTrader.Domain;

public sealed record EventValidationRequest(string Id, string EventId, string Category, bool Occurred,
    DateTimeOffset ReviewedAt, string Reviewer, string Method, string Rationale, EvidenceExcerptRequest[] Evidence);
