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
    string? RunId = null,
    int DeferredItems = 0)
{
    public string RequestedScope => "configured-fed-rss-feeds";
    public string EffectiveScope => $"{FeedsChecked} feeds; {DiscoveredItems} discovered items";
    public string CoverageBasis => "fed-discovered-links-not-an-independent-inventory";
    public string RetrievalStatus
    {
        get
        {
            if (Errors.Length > 0)
            {
                return DiscoveredItems == 0 ? "failed" : "partial";
            }
            if (DeferredItems > 0)
            {
                return "partial";
            }
            return DiscoveredItems == 0 ? "empty" : "complete";
        }
    }
    public string UsabilityStatus => PartialDocuments > 0 || FailedDocuments > 0 || SkippedItems > 0 || Errors.Length > 0 || DeferredItems > 0 ? "partial" : "complete";
    public string CoverageStatus => RetrievalStatus == "failed" ? "failed" : "partial";
    public string[] CoverageReasons => ["NoIndependentFedInventory", .. UsabilityStatus == "partial" ? new[] { "UnresolvedSourceOrExtractionReservations" } : Array.Empty<string>(),
        .. DeferredItems > 0 ? new[] { "FeedItemBudgetReached" } : Array.Empty<string>()];
}

