namespace AlgoTrader.News;

public sealed record NewsAnalysis(string[] EventIds, string[] DocumentVersionIds, NewsFinding[] Findings, NewsPassage[] Passages, string ModelVersion, string[] Warnings);
