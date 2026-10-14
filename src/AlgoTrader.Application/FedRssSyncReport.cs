namespace AlgoTrader.Application;

public sealed record FedRssSyncReport(
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    int FeedsChecked,
    int DiscoveredItems,
    int NewDocuments,
    int RefreshedDocuments,
    int SkippedItems,
    string[] Errors,
    int UnchangedDocuments = 0,
    int LinkedDocuments = 0,
    int PartialDocuments = 0,
    int FailedDocuments = 0,
    string? RunId = null);

