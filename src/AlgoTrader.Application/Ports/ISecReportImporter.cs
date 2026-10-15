using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface ISecReportImporter
{
    Task<CorporateImportResult> ImportAsync(string cik, CancellationToken cancellationToken);
}
