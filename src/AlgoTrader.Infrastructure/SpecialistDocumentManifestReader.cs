using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Persistence;

namespace AlgoTrader.Infrastructure;

public sealed class SpecialistDocumentManifestReader(SpecialistDatabaseOptions databases) : IDocumentManifestReader
{
    public async Task<DocumentExtractionManifest?> ReadManifestAsync(string versionId, CancellationToken cancellationToken)
    {
        DocumentExtractionManifest? found = null;
        foreach (var domain in new[] { PersistenceDomain.News, PersistenceDomain.Equity, PersistenceDomain.Macro })
        {
            var manifest = await new SqliteDocumentManifestReader(databases.Connection(domain)).ReadManifestAsync(versionId, cancellationToken);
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
