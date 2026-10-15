namespace AlgoTrader.HostV6;

public sealed record ArchiveImportRequest(DateOnly From, DateOnly To, int MaxDays = 7, int MaxRowsPerDay = 10000,
    bool RefreshArchive = false);
