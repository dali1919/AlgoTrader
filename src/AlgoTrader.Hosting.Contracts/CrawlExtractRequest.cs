namespace AlgoTrader.HostV6;

/// <param name="MaxTextCharacters">Legacy validation-only parameter. Extraction and persistence preserve full text.</param>
public sealed record CrawlExtractRequest(int MaxCaptures = 20, int MaxTextCharacters = 40000, bool RetryFailures = false);
