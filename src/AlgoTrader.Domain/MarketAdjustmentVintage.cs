namespace AlgoTrader.Domain;

public sealed record MarketAdjustmentVintage(string VersionId, DateTimeOffset PublishedAtUtc,
    DateTimeOffset CapturedAtUtc, string ContentSha256)
{
    public bool IsValid() => !string.IsNullOrWhiteSpace(VersionId) && VersionId.Length <= 256
        && PublishedAtUtc != default && CapturedAtUtc >= PublishedAtUtc
        && ContentSha256 is { Length: 64 }
        && ContentSha256.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');
}
