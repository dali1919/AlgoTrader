namespace AlgoTrader.HostV6;

public interface IMacroDataProvider : IDataProvider
{
    Task<IReadOnlyList<MacroDataObservation>> GetObservationsAsync(
        string series,
        CancellationToken cancellationToken);
}
