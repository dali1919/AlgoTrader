using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Persistence;

public sealed class SpecialistSourceRouter(ISpecialistPersistenceProvider provider, IDocumentSourceReader? documents = null,
    ICorporateReportVersionReader? filings = null) : INativeSourceVersionReader
{
    private INativeSourceVersionReader Reader(PersistenceDomain domain) => provider.Resolve<INativeSourceVersionReader>(domain);
    public Task<NativeMacroVintage> GetMacroAsync(string versionId, CancellationToken cancellationToken) => Reader(PersistenceDomain.Macro).GetMacroAsync(versionId, cancellationToken);
    public Task<CorporateReportSource> GetFilingAsync(string versionId, CancellationToken cancellationToken) =>
        filings is null ? Reader(PersistenceDomain.Equity).GetFilingAsync(versionId, cancellationToken) : filings.GetFilingAsync(versionId, cancellationToken);
    public Task<NativeNewsEvent> GetNewsEventAsync(string versionId, CancellationToken cancellationToken) => Reader(PersistenceDomain.News).GetNewsEventAsync(versionId, cancellationToken);
    public Task<NativeMarketObservation> GetMarketAsync(string versionId, CancellationToken cancellationToken) => Reader(PersistenceDomain.Risk).GetMarketAsync(versionId, cancellationToken);

    public async Task<AnalysisDocumentSource> GetDocumentAsync(string versionId, CancellationToken cancellationToken)
    {
        if (documents is not null)
        {
            return await documents.GetDocumentAsync(versionId, cancellationToken);
        }
        AnalysisDocumentSource? found = null;
        foreach (var domain in new[] { PersistenceDomain.News, PersistenceDomain.Equity, PersistenceDomain.Macro })
        {
            try
            {
                var row = await Reader(domain).GetDocumentAsync(versionId, cancellationToken);
                if (found is not null && (found.ContentHash != row.ContentHash || found.SourceUrl != row.SourceUrl))
                {
                    throw new InvalidDataException("Document ID is ambiguous across specialists.");
                }
                found = row;
            }
            catch (KeyNotFoundException)
            {
                // A missing version is expected when querying an unrelated specialist.
            }
        }
        return found ?? throw new KeyNotFoundException("Document version is absent from all specialist stores.");
    }
}
