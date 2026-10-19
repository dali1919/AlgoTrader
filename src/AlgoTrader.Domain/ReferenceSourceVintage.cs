namespace AlgoTrader.Domain;

public sealed record ReferenceSourceVintage(string VersionId, string Publisher, string Url,
    DateTimeOffset PublishedAtUtc, DateTimeOffset CapturedAtUtc, string ContentSha256, DateOnly From, DateOnly To);
