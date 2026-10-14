using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.Equity;

namespace AlgoTrader.Infrastructure;

public sealed class NativeEquityEvidenceReader(INativeSourceVersionReader reader) : IEquityEvidenceReader
{
    public async Task<CorporateReportSource[]> ReadAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        if (context.Inputs.Any(x => x.Family != "filing"))
        {
            throw new ArgumentException("Annual reported equity analysis accepts only frozen official filing references; price valuation requires a future proven issuer/share-class mapping.");
        }
        var rows = new List<CorporateReportSource>();
        foreach (var input in context.Inputs)
        {
            rows.Add(await reader.GetFilingAsync(input.VersionId, cancellationToken));
        }
        return rows.ToArray();
    }
}
