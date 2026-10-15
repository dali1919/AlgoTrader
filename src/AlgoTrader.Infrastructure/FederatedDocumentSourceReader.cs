using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class FederatedDocumentSourceReader(IReadOnlyList<IDocumentSourceReader> readers) : IDocumentSourceReader
{
    public async Task<AnalysisDocumentSource> GetDocumentAsync(string versionId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        AnalysisDocumentSource? found = null;
        foreach (var reader in readers)
        {
            try
            {
                var row = await reader.GetDocumentAsync(versionId, cancellationToken);
                if (found is not null && (found.ContentHash != row.ContentHash || found.SourceUrl != row.SourceUrl))
                {
                    throw new InvalidDataException("Document ID is ambiguous across specialists.");
                }
                found = row;
            }
            catch (KeyNotFoundException)
            {
                // A missing version is expected when querying an unrelated specialist.
            }
        }
        return found ?? throw new KeyNotFoundException("Document version is absent from all specialist stores.");
    }
}
