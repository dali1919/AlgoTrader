using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class FederatedDocumentManifestReader(IReadOnlyList<IDocumentManifestReader> readers) : IDocumentManifestReader
{
    public async Task<DocumentExtractionManifest?> ReadManifestAsync(string versionId, CancellationToken cancellationToken)
    {
        DocumentExtractionManifest? found = null;
        foreach (var reader in readers)
        {
            var manifest = await reader.ReadManifestAsync(versionId, cancellationToken);
            if (manifest is not null)
            {
                if (found is not null && System.Text.Json.JsonSerializer.Serialize(found) != System.Text.Json.JsonSerializer.Serialize(manifest))
                {
                    throw new InvalidDataException("Document manifest conflicts across specialist stores.");
                }
                found = manifest;
            }
        }
        return found;
    }
}
