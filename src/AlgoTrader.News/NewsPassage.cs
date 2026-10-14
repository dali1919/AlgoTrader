namespace AlgoTrader.News;

public sealed record NewsPassage(string DocumentVersionId, string ContentHash, int Start, int Length, string Text);
