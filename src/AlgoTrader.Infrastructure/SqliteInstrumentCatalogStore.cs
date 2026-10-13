using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SqliteInstrumentCatalogStore(string connectionString) : IInstrumentCatalogStore
{
    public Task InitializeAsync(CancellationToken cancellationToken)
    {
        _ = connectionString;
        throw new NotImplementedException();
    }

    public Task SaveAsync(InstrumentCatalogSnapshot snapshot, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }

    public Task<InstrumentCatalogSnapshot?> GetAsync(string id, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
    }
}
