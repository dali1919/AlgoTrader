namespace AlgoTrader.News;

public sealed record NewsFinding(string EventType, string[] Entities, double Sentiment, string DocumentVersionId, string Quote, int Start, int Length);
