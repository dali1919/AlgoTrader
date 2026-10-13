using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IEventEvidenceStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task<EventEvidenceValidation> SaveAsync(EventValidationRequest request, CancellationToken cancellationToken);
    Task<EventEvidenceValidation?> GetAsync(string id, CancellationToken cancellationToken);
}
