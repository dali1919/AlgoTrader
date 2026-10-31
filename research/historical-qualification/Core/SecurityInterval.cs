namespace HistoricalQualification;

public sealed record SecurityInterval(string SecurityId, string IssuerCik, string Provider, string Symbol,
    DateOnly From, DateOnly Until, string Evidence, DateTimeOffset EvidenceAvailableAt);
