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
    string? RunId = null)
{
    public string RequestedScope => $"fed-archives:{StartYear}-{FinishedAt.UtcDateTime.Year}";
    public string EffectiveScope => $"{ArchiveIndexesChecked} indexes; {DiscoveredItems} discovered items";
    public string CoverageBasis => "fed-discovered-links-not-an-independent-inventory";
    public string RetrievalStatus
    {
        get
        {
            if (Errors.Length > 0)
            {
                return DiscoveredItems == 0 ? "failed" : "partial";
            }
            return DiscoveredItems == 0 ? "empty" : "complete";
        }
    }
    public string UsabilityStatus => PartialDocuments > 0 || FailedDocuments > 0 || SkippedItems > 0 || Errors.Length > 0 ? "partial" : "complete";
    public string CoverageStatus => RetrievalStatus == "failed" ? "failed" : "partial";
    public string[] CoverageReasons => ["NoIndependentFedInventory", .. UsabilityStatus == "partial" ? new[] { "UnresolvedSourceOrExtractionReservations" } : Array.Empty<string>()];
}

