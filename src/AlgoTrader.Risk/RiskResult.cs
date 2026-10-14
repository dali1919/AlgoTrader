using AlgoTrader.Domain;

namespace AlgoTrader.Risk;

public sealed record RiskResult(bool HasPortfolio, AnalysisMetric[] Metrics, string[] Alerts, RiskAnalysis? Analysis = null);
