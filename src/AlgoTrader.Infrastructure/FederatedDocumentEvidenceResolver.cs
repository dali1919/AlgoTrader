using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class FederatedDocumentEvidenceResolver(IReadOnlyList<IDocumentEvidenceReader> readers) : IDocumentEvidenceResolver
{
    public async Task<FrozenDocumentEvidence> ResolveAsync(EvidenceExcerptRequest reference, DateTimeOffset reviewedAt, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FrozenDocumentEvidence? found = null;
        foreach (var reader in readers)
        {
            var evidence = await reader.TryResolveAsync(reference, reviewedAt, cancellationToken);
            if (evidence is not null)
            {
                if (found is not null && found != evidence)
                {
                    throw new ArgumentException("Documentary version has conflicting specialist evidence.");
                }
                found = evidence;
            }
        }
        return found ?? throw new ArgumentException("Document version is missing, incomplete or unavailable at review.");
    }
}
