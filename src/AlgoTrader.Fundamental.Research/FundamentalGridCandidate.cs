using AlgoTrader.Ensemble.ML;

namespace AlgoTrader.Fundamental.Research;

public sealed record FundamentalGridCandidate(double L2, int HistoryYears, string Status,
    ProbabilityMetrics? Metrics, string? Reason);
