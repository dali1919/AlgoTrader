using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Macro;

namespace AlgoTrader.Infrastructure;

public sealed class NativeMacroEvidenceReader(INativeSourceVersionReader reader) : IMacroEvidenceReader
{
    public async Task<NativeMacroVintage[]> ReadAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        if (context.Inputs.Any(x => x.Family != "macro"))
        {
            throw new ArgumentException("Macro analysis accepts only frozen macro source references.");
        }
        var rows = new List<NativeMacroVintage>();
        foreach (var input in context.Inputs)
        {
            rows.Add(await reader.GetMacroAsync(input.VersionId, cancellationToken));
        }
        return rows.ToArray();
    }
}
