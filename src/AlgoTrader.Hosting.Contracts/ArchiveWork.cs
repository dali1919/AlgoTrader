namespace AlgoTrader.HostV6;

public sealed record ArchiveWork(string Key, string Lease, string? CaptureId, int NextRow, int Rejected, bool Complete);
