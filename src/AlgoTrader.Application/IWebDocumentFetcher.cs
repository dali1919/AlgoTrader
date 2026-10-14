using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public sealed record WebDocumentLink(string Url, string Label);

public sealed record WebDocumentFetchResult(
    bool Success,
    bool NotModified,
    string? Text,
    IReadOnlyList<WebDocumentLink> Links,
    string? EntityTag,
    DateTimeOffset? LastModified,
    string? MediaType,
    bool IsPartial,
    string? Error,
    byte[]? RawBytes = null,
    string? ResponseUrl = null,
    int? HttpStatus = null,
    bool RawComplete = false,
    DocumentExtractionManifest? ExtractionManifest = null);

public interface IWebDocumentFetcher
{
    Task<string?> FetchTextAsync(string url, CancellationToken cancellationToken);

    async Task<WebDocumentFetchResult> FetchDocumentAsync(
        string url,
        string? entityTag,
        DateTimeOffset? lastModified,
        CancellationToken cancellationToken)
    {
        var text = await FetchTextAsync(url, cancellationToken);
        return new WebDocumentFetchResult(
            text is not null,
            false,
            text,
            Array.Empty<WebDocumentLink>(),
            null,
            null,
            "text/html",
            false,
            text is null ? "FetchFailed" : null);
    }
}

