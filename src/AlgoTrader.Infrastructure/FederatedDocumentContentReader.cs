using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class FederatedDocumentContentReader(IReadOnlyList<IDocumentContentReader> readers) : IDocumentContentReader
{
    private async Task<IDocumentContentReader> ResolveAsync(string versionId, CancellationToken cancellationToken)
    {
        IDocumentContentReader? found = null;
        DocumentContentDescriptor? descriptor = null;
        foreach (var reader in readers)
        {
            try
            {
                var current = await reader.GetDescriptorAsync(versionId, cancellationToken);
                if (descriptor is not null && descriptor.ContentHash != current.ContentHash)
                {
                    throw new InvalidDataException("Document ID has conflicting specialist content.");
                }
                descriptor = current;
                found = reader;
            }
            catch (KeyNotFoundException)
            {
                // The version may belong to a different specialist.
            }
        }
        return found ?? throw new KeyNotFoundException("Document version is absent from specialist stores.");
    }

    public async Task<DocumentContentDescriptor> GetDescriptorAsync(string versionId, CancellationToken cancellationToken) =>
        await (await ResolveAsync(versionId, cancellationToken)).GetDescriptorAsync(versionId, cancellationToken);

    public async Task<Stream> OpenFullTextUtf8Async(string versionId, CancellationToken cancellationToken) =>
        await (await ResolveAsync(versionId, cancellationToken)).OpenFullTextUtf8Async(versionId, cancellationToken);

    public async Task<string> ReadTextAsync(string versionId, CancellationToken cancellationToken, long? maximumBytes = null) =>
        await (await ResolveAsync(versionId, cancellationToken)).ReadTextAsync(versionId, cancellationToken, maximumBytes);
}
