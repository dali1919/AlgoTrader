namespace AlgoTrader.HostV6;

public sealed record MacroDataSyncReport(
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    int NewVintageRows,
    string[] Errors);
