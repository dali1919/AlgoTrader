using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class SecCorporateReportImporter
{
    public SecCorporateReportImporter(HttpClient http, string connectionString, SecSourceOptions options)
    {
        _ = http;
        _ = connectionString;
        _ = options;
    }
    public Task<CorporateImportResult> ImportAsync(string cik, CancellationToken cancellationToken) =>
        Task.FromResult(new CorporateImportResult("", [], [], "SEC recent submissions only"));
}
