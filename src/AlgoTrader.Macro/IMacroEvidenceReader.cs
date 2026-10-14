using AlgoTrader.Domain;
namespace AlgoTrader.Macro;

public interface IMacroEvidenceReader
{
    Task<NativeMacroVintage[]> ReadAsync(AnalysisContext context, CancellationToken cancellationToken);
}
