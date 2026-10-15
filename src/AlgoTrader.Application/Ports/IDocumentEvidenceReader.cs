using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IDocumentEvidenceReader
{
    Task<FrozenDocumentEvidence?> TryResolveAsync(EvidenceExcerptRequest reference, DateTimeOffset reviewedAt, CancellationToken cancellationToken);
}
