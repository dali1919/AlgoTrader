namespace AlgoTrader.Domain;

public sealed record NativeNewsEvent(string VersionId, string GlobalEventId, DateOnly EventDate, DateOnly DateAdded,
    string Actor1, string Actor2, string EventCode, double? Goldstein, int? Mentions, double? AverageTone,
    string ArticleUrl, string RawLine, string CaptureId, DateTimeOffset AvailableAtUtc, DateTimeOffset RecordedAtUtc, DateTimeOffset CapturedAtUtc);
