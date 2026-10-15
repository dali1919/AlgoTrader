using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Persistence.Equity;

public interface ICorporateReportStore : ICorporateReportReader, ICorporateReportVersionReader
{
    Task InitializeAsync(CancellationToken cancellationToken);
    Task SaveAsync(CorporateReportSource source, CancellationToken cancellationToken);
}
