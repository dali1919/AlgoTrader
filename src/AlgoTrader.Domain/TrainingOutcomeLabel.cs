namespace AlgoTrader.Domain;

public sealed record TrainingOutcomeLabel(string EventId, DateTimeOffset AsOf, DateTimeOffset OutcomeKnownAt,
    DateTimeOffset AvailableAt, bool Occurred, double? ForwardReturn, string? EvidenceUrl = null);
