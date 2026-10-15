namespace AlgoTrader.HostV6;

public sealed record ArchiveDayProgress(DateOnly Day, string? CaptureId, int NextRow, int Rejected, bool Complete);
