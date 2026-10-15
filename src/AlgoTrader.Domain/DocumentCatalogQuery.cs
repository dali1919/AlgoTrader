namespace AlgoTrader.Domain;

public sealed record DocumentCatalogQuery(DateTimeOffset AsOfUtc, string? Scope = null, string? Provider = null,
    DateTimeOffset? PublishedFromUtc = null, DateTimeOffset? PublishedToUtc = null, string? Status = null,
    string? SourceUrl = null, bool IncludeHistory = false, int Offset = 0, int Limit = 50, string? Cursor = null)
{
    public void Validate(int maximumLimit = 200)
    {
        if (Cursor is not null)
        {
            _ = DocumentCatalogCursor.Decode(Cursor);
            if (Offset != 0)
            {
                throw new ArgumentException("Cursor continuation requires offset zero");
            }
        }
        if (Offset is < 0 or > 10000 || Limit < 1 || Limit > maximumLimit || PublishedFromUtc > PublishedToUtc
            || Scope is not (null or "news" or "macro" or "equity")
            || Status is not (null or "complete" or "partial" or "landing_page_only" or "failed")
            || Provider is { Length: 0 or > 100 } || SourceUrl is { Length: 0 or > 4096 })
        {
            throw new ArgumentException("Invalid document scope, quality, date or pagination bounds");
        }
    }
}
