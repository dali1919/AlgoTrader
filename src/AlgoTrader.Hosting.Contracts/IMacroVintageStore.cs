namespace AlgoTrader.HostV6;

public interface IMacroVintageStore
{
    Task<MacroVintage[]> ReadAsync(string series, DateTimeOffset asOf, CancellationToken cancellationToken);
}
