namespace AlgoTrader.MachineLearning;

public sealed record MlPromotionDecision(string CandidateId, string? CurrentId, string TargetId, string SchemaId,
    DateTimeOffset ValidationStart, DateTimeOffset ValidationKnownThrough, int Rows, int Sessions,
    double CandidateBrier, double FrequencyBrier, double? CurrentBrier, double FrequencyImprovementLower95,
    double? CurrentImprovementLower95, string PolicySha256, string EvidenceSha256, bool Approved,
    string Status = "ResearchOnlyNotPredictiveCertification");
