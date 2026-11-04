using HistoricalQualification;

namespace JointAdmission;

public sealed record ReviewedScope(string Symbol, string IssuerCik, string SecurityId, string PriceBasis,
    string IdentityReview, string EventsReview, EvidenceSource[] Primary, EvidenceSource Reference,
    EvidenceSource[] Documents, SecurityInterval[] Registry, DateOnly[] ExcludedSessions);
