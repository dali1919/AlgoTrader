namespace AlgoTrader.Domain;

public sealed record DocumentIngestionItem(string Id, string RunId, string Kind, string SourceUrl,
    string PayloadJson, string? ParentItemId, string? CaptureId, string Status, string? Reason);
