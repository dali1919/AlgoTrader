using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteDocumentManifestReader : IDocumentManifestReader
{
    public SqliteDocumentManifestReader(string connectionString) { _ = connectionString; }
    public Task<DocumentExtractionManifest?> ReadManifestAsync(string versionId, CancellationToken cancellationToken) => Task.FromResult<DocumentExtractionManifest?>(null);
}
