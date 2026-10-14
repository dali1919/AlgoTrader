using AlgoTrader.Domain;

namespace AlgoTrader.Risk;

public sealed record RiskAnalysis(string[] Symbols, DateTimeOffset[] Sessions, AnalysisMetric[] Metrics, double?[][] Correlations, string[] Warnings, bool HasPortfolio);
