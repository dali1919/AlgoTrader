namespace AlgoTrader.Domain;

public sealed record DocumentFetchCapture(string Id, string SourceUrl, string ResponseUrl, DateTimeOffset CapturedAt,
    int? HttpStatus, string? MediaType, string? EntityTag, DateTimeOffset? LastModified,
    byte[]? RawBytes, bool RawComplete, string? Error);
