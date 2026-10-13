using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteEventEvidenceStore(string connectionString, TimeProvider? clock = null) : IEventEvidenceStore
{
    public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<EventEvidenceValidation> SaveAsync(EventValidationRequest request, CancellationToken cancellationToken) =>
        throw new NotImplementedException(connectionString + clock?.GetUtcNow().ToString());

    public Task<EventEvidenceValidation?> GetAsync(string id, CancellationToken cancellationToken) => throw new NotImplementedException();
}
