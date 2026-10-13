namespace AlgoTrader.Application;

public sealed record FedArchiveBackfillReport(
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    int StartYear,
    int ArchiveIndexesChecked,
    int DiscoveredItems,
    int NewDocuments,
    int RefreshedDocuments,
    int UnchangedDocuments,
    int LinkedDocuments,
    int PartialDocuments,
    int FailedDocuments,
    int SkippedItems,
    string[] Errors,
    string? RunId = null);

