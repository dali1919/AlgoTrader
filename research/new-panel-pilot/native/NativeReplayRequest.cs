namespace AlgoTrader.Research.NativePanelReplay;

public sealed record NativeReplayRequest(string Symbol, string Cik, DateTimeOffset DecisionAt,
    string SourcePath, string SourceHash, int MaximumAgeDays,
    DateTimeOffset ObservedAt = default,
    string? DebtCalculationManifestPath = null, string? DebtCalculationManifestSha256 = null);

