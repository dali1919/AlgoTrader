using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Macro;
namespace AlgoTrader.Infrastructure;
public sealed class NativeMacroEvidenceReader(INativeSourceVersionReader reader) : IMacroEvidenceReader
{
    public Task<NativeMacroVintage[]> ReadAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        _ = reader;
        throw new NotImplementedException();
    }
}
