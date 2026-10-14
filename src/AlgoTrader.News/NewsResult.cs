using AlgoTrader.Domain;

namespace AlgoTrader.News;

public sealed record NewsResult(string[] EventIds, string[] DocumentVersionIds, AnalysisMetric[] Sentiments, string[] Warnings, NewsAnalysis? Analysis = null);
