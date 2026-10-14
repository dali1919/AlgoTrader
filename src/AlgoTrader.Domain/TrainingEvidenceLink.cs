namespace AlgoTrader.Domain;

public sealed record TrainingEvidenceLink(string EventId, DateTimeOffset AsOf, string Purpose,
    EventEvidenceValidation Validation, string? DocumentVersionId = null);
