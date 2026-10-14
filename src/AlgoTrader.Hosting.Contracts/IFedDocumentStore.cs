using AlgoTrader.Application;

namespace AlgoTrader.HostV6;

public interface IFedDocumentStore
{
    Task<FedDocumentState?> FindExistingAsync(
        string sourceUrl,
        CancellationToken cancellationToken);
    Task<IReadOnlyList<WebDocumentLink>> ReadStoredAssetsAsync(
        string parentId,
        CancellationToken cancellationToken);
    Task<FedDocumentWriteResult> PersistDocumentAsync(
        string id,
        string sourceUrl,
        string title,
        DateTimeOffset publishedAt,
        string text,
        string documentType,
        string status,
        string? parentDocumentId,
        string? entityTag,
        DateTimeOffset? lastModified,
        DateTimeOffset retrievedAt,
        CancellationToken cancellationToken,
        FedTrackedDocumentFetch tracked,
        string publicationBasis,
        string? publicationCaptureId, string extractorVersion);
    Task PersistAssetLinkAsync(
        string parentId,
        WebDocumentLink link,
        string assetType,
        string status,
        string contentHash,
        DateTimeOffset retrievedAt,
        CancellationToken cancellationToken);
    Task UpdateFetchMetadataAsync(
        string id,
        string? entityTag,
        DateTimeOffset? lastModified,
        DateTimeOffset checkedAt,
        CancellationToken cancellationToken);
    Task UpdateExtractionStatusAsync(
        string id,
        string status,
        CancellationToken cancellationToken);
    Task RecordErrorAsync(
        string sourceUrl,
        string stage,
        Exception exception,
        CancellationToken cancellationToken);
    Task RecordErrorAsync(
        string sourceUrl,
        string stage,
        string error,
        CancellationToken cancellationToken);
}
