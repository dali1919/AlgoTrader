namespace AlgoTrader.Domain;

public sealed record DocumentCatalogEntry(string Scope, string DocumentId, string VersionId, string Provider,
    string SourceUrl, string Publisher, DateTimeOffset PublishedAt, DateTimeOffset CapturedAt,
    DateTimeOffset FirstAvailableAt, DateTimeOffset AvailableAt, string DocumentType, string Status,
    string ContentHash, string ExtractorVersion, bool IsLatestAsOf, string[] QualityReasons, string AvailabilityBasis, string PublicationBasis)
{
    public bool HasCompleteExtraction => Status == "complete" && QualityReasons.Length == 0;
}
