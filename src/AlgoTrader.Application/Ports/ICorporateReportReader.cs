using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface ICorporateReportReader
{
    Task<CorporateReportSource[]> ReadReportsAsync(string issuerId, DateTimeOffset asOfUtc, string temporalMode, CancellationToken cancellationToken);
}
