using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class VerifiedDocumentContentReader : IDocumentContentReader
{
    public VerifiedDocumentContentReader(string connectionString, ContentStorageOptions? options = null) { }
    public Task<DocumentContentDescriptor> GetDescriptorAsync(string versionId, CancellationToken cancellationToken) => throw new NotSupportedException("Full-content resolution is not implemented.");
    public Task<Stream> OpenFullTextUtf8Async(string versionId, CancellationToken cancellationToken) => throw new NotSupportedException("Full-content resolution is not implemented.");
    public Task<string> ReadTextAsync(string versionId, CancellationToken cancellationToken, long? maximumBytes = null) => throw new NotSupportedException("Full-content resolution is not implemented.");
}
