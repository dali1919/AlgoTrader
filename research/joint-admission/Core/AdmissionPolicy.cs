namespace JointAdmission;

public sealed record AdmissionPolicy(string Id, string TemporalMode, DateOnly From, DateOnly Through,
    DateTimeOffset EvidenceCutoff, EvidenceSource Calendar, EvidenceSource Fundamentals,
    ReviewedScope[] Scopes, string[] UnresolvedSymbols,
    string FundamentalProfile = AlgoTrader.Fundamental.Features.CorporateFeatureProfiles.Nine);
