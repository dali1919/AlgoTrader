namespace AlgoTrader.Domain;

public sealed record NewsArticleSource(string ArticleId, string Url, string? TextVersionId, string Status, string? Reason,
    string? ContentHash, DateTimeOffset? AvailableAtUtc, DateTimeOffset? RecordedAtUtc);
