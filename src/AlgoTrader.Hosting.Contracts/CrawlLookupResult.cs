namespace AlgoTrader.HostV6;

public sealed record CrawlLookupResult(CrawlCapture[] Captures, string RunId, CrawlIndexDiagnostic[] Indexes,
    string RetrievalStatus, string UsabilityStatus, int? NextIndexOffset, string[] Errors, string[] SelectedIndexes)
{
    public bool HasMore => NextIndexOffset is not null || Indexes.Any(index => index.NextPage is not null);
}
