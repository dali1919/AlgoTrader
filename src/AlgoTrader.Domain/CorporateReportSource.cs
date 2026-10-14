namespace AlgoTrader.Domain;

public sealed record CorporateReportSource(string Id, string IssuerId, string Accession, string Form,
    DateTimeOffset PublishedAtUtc, DateTimeOffset RecordedAtUtc, string TextVersionId, string Status,
    string FactsCaptureId, CorporateFact[] Facts, string? SubmissionsCaptureId = null);
