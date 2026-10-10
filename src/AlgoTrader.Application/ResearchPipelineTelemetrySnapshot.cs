namespace AlgoTrader.Application;

public sealed record ResearchPipelineTelemetrySnapshot(
    long Runs,
    long DocumentsProcessed,
    long DocumentsExtracted,
    long DocumentsSkipped,
    double TotalDurationMilliseconds);
