using AlgoTrader.HostV6;

namespace AlgoTrader.Tests.DataCertification.Tests;

internal sealed class SupplementMacroProvider : IMacroDataProvider
{
    public string Name => "FredAlfred";

    public Task<IReadOnlyList<MacroDataObservation>> GetObservationsAsync(string series, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<MacroDataObservation>>([]);
}
