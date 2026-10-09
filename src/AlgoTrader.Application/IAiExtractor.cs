using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public interface IAiExtractor
{
    string Version => GetType().FullName ?? "unknown";

    decimal MaximumCostUsd(SourceDocument document) => 0.03m;
    Task<(string Json, decimal ActualCostUsd)> ExtractAsync(SourceDocument doc, CancellationToken cancellationToken);
}
