namespace AlgoTrader.Domain;

public sealed record EvidenceExcerptRequest(string DocumentVersionId, string ExpectedContentHash, string Excerpt);
