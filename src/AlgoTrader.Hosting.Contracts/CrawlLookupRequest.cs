namespace AlgoTrader.HostV6;

public sealed record CrawlLookupRequest(string Url, int MaxIndexes = 4, string[]? CrawlIds = null,
    int? FromYear = null, int? ToYear = null, int IndexOffset = 0, int Page = 0, int MaxPagesPerIndex = 1);
