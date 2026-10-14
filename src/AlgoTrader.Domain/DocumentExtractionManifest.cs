namespace AlgoTrader.Domain;

public sealed record DocumentExtractionManifest(string Format, bool SourceCaptureComplete, int? TotalPages, int? ProcessedPages,
    int FailedPages, int OcrPendingPages, bool Truncated, string ConfigurationHash, DocumentExtractionPage[] Pages);
