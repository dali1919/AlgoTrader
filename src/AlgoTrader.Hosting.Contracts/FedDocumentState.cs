using AlgoTrader.Application;

namespace AlgoTrader.HostV6;

public sealed record FedDocumentState(
        string Id,
        string Text,
        string ContentHash,
        string? EntityTag,
        DateTimeOffset? LastModified,
        string ExtractionStatus,
        string DocumentType,
        string? ParentDocumentId,
        string PublishedAt,
        string FirstAvailableAt,
        string ExtractorVersion);
