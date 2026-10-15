using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface ICorporateReportVersionReader
{
    Task<CorporateReportSource> GetFilingAsync(string versionId, CancellationToken cancellationToken);
}
