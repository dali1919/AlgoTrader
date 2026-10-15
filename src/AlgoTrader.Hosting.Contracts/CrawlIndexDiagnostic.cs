namespace AlgoTrader.HostV6;

public sealed record CrawlIndexDiagnostic(string Crawl, string Status, int FirstPage, int? NextPage,
    int? TotalPages, int Captures, string? Reason);
