namespace AlgoTrader.Domain;

public sealed record DocumentExtractionResult(string AttemptId, string CaptureId, DateTimeOffset FinishedAt,
    string Status, string? Error, long? VersionId = null);
