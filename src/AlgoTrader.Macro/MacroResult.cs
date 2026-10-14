using AlgoTrader.Domain;
namespace AlgoTrader.Macro;

public sealed record MacroResult(string Regime, AnalysisMetric[] Metrics, string[] Warnings,
    MacroMetricEvidence[]? Evidence = null);
