using AlgoTrader.Application;
using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;
using AlgoTrader.News;

namespace AlgoTrader.Infrastructure;

public sealed class VerifiedNewsAgent(INativeSourceVersionReader sources, IInputSnapshotStore snapshots, IAgentContractStore results,
    INewsEvidenceModel model, IMonthlyDocumentQuota quota, SqliteNewsModelCache cache, NewsAgentOptions options) : INewsAgent
{
    public Task<NewsResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        _ = sources;
        _ = snapshots;
        _ = results;
        _ = model;
        _ = quota;
        _ = cache;
        _ = options;
        throw new NotSupportedException("RED: verified news workflow not implemented.");
    }
}
