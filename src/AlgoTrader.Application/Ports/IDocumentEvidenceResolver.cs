using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IDocumentEvidenceResolver
{
    Task<FrozenDocumentEvidence> ResolveAsync(EvidenceExcerptRequest reference, DateTimeOffset reviewedAt, CancellationToken cancellationToken);
}
