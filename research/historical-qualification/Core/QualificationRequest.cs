namespace HistoricalQualification;

public sealed record QualificationRequest(DateTimeOffset EvidenceCutoff, SecurityInterval[] Registry,
    CoverageSeries[] Series);
