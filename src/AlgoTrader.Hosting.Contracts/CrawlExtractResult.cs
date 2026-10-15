namespace AlgoTrader.HostV6;

public sealed record CrawlExtractResult(int Examined, int Imported, int Skipped, string[] Errors, string? RunId = null,
    int Remaining = 0, string RetrievalStatus = "complete", string UsabilityStatus = "complete", int RetryExhausted = 0)
{
    public string TextPolicy => "full-text";
    public bool HasMore => Remaining > 0;
}
