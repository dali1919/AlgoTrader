namespace AlgoTrader.MarketData;

public sealed record MarketHistorySyncResult(
    int ProcessedBars,
    int NewlyAddedRows,
    int NewlyAddedHistoricalRows,
    string[] ProvidersUsed,
    string[] Errors,
    MarketAssetCoverage[]? Coverage = null,
    int ReconciledHistoricalRows = 0,
    int QuarantinedBars = 0)
{
    public string RetrievalStatus => CoverageStatus == "complete" && Coverage!.All(item => item.ExpectedSessions == 0)
        ? "empty"
        : CoverageStatus;

    public string UsabilityStatus => CoverageStatus;

    public string CoverageStatus => Coverage is { Length: > 0 } && Coverage.All(item => item.CoverageStatus == "complete")
        ? "complete"
        : ProcessedBars == 0 && Errors.Length > 0 && Coverage?.All(item => item.ObservedSessions == 0) == true
            ? "failed"
            : "partial";
}
