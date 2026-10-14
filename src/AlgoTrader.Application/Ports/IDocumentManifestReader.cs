using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IDocumentManifestReader
{
    Task<DocumentExtractionManifest?> ReadManifestAsync(string versionId, CancellationToken cancellationToken);
}
