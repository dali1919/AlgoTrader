using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IMacroVintageReader
{
    Task<NativeMacroVintage[]> ReadVintagesAsync(string series, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken);
}
