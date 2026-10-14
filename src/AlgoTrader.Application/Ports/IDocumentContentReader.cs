using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IDocumentContentReader
{
    Task<DocumentContentDescriptor> GetDescriptorAsync(string versionId, CancellationToken cancellationToken);
    Task<Stream> OpenFullTextUtf8Async(string versionId, CancellationToken cancellationToken);
    Task<string> ReadTextAsync(string versionId, CancellationToken cancellationToken, long? maximumBytes = null);
}
