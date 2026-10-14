using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Persistence.Macro;

public interface IMacroSourceStore : IMacroVintageReader
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveAsync(string series, DateOnly date, double value, DateTimeOffset availableAt, string source, CancellationToken cancellationToken);
}
