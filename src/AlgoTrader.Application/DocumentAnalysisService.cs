using System.Security.Cryptography;
using System.Text;
using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public sealed class DocumentAnalysisService(
    IAiExtractor extractor,
    IBudgetGuard budget,
    IMonthlyDocumentQuota quota,
    IExtractionCache cache)
{
    private readonly SemaphoreSlim _analysisGate = new(1, 1);

    public string Version => extractor.Version;

    public async Task<string?> AnalyzeAsync(SourceDocument document, CancellationToken cancellationToken)
    {
        // Both entry points share this coordinator; quota reservations are also atomic across processes.
        await _analysisGate.WaitAsync(cancellationToken);
        try
        {
            var content = Encoding.UTF8.GetBytes(extractor.Version + "\n" + document.Text);
            var cacheKey = Convert.ToHexString(SHA256.HashData(content));
            var cachedResult = await cache.FindAsync(cacheKey, cancellationToken);
            if (cachedResult is not null)
            {
                return cachedResult;
            }

            var reservation = await budget.ReserveAsync("ai", extractor.MaximumCostUsd(document), cancellationToken);
            if (reservation is null)
            {
                return null;
            }

            if (!await quota.TryReserveAsync(cancellationToken))
            {
                await budget.SettleAsync(reservation, 0, cancellationToken);
                return null;
            }

            // Unknown-cost failures retain the reservation; billable requests are not automatically retried.
            var (json, actualCost) = await extractor.ExtractAsync(document, cancellationToken);
            await budget.SettleAsync(reservation, actualCost, cancellationToken);
            await cache.SaveAsync(cacheKey, json, extractor.Version, cancellationToken);
            return json;
        }
        finally
        {
            _analysisGate.Release();
        }
    }
}
