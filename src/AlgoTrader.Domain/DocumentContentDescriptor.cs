namespace AlgoTrader.Domain;

public sealed record DocumentContentDescriptor(string VersionId, string ContentHash, string StorageMode,
    string? PayloadId, long DecodedByteCount);
