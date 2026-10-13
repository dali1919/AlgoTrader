using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IInstrumentCatalogStore
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveAsync(InstrumentCatalogSnapshot snapshot, CancellationToken cancellationToken);
    Task<InstrumentCatalogSnapshot?> GetAsync(string id, CancellationToken cancellationToken);
}
