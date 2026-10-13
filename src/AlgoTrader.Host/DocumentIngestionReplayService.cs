using AlgoTrader.Domain;

namespace AlgoTrader.HostV6;

public sealed class DocumentIngestionReplayService(string connection, HistoricalDocumentAdapters adapter, CommonCrawlWarcReader reader)
{
    public Task<DocumentIngestionRun> ReplayAsync(DocumentReplayRequest request, CancellationToken cancellationToken)
    {
        _ = connection;
        _ = adapter;
        _ = reader;
        throw new NotImplementedException("Explicit raw replay is required by the next TDD increment.");
    }
}
