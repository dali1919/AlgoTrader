using AlgoTrader.Domain;

namespace AlgoTrader.Equity;

public sealed record EquityResult(string? InstrumentId, AnalysisMetric[] Metrics, string[] Warnings,
    EquityMetricEvidence[]? Evidence = null, string? IssuerId = null);
