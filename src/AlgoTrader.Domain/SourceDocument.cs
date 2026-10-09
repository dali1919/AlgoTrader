namespace AlgoTrader.Domain;

public record SourceDocument(string Id, string Mission, string Title, string Url, string Text, DateTimeOffset FirstSeenAt, string Sha256);
