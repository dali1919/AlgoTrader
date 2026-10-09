using AlgoTrader.Domain;

namespace AlgoTrader.Application;

public interface IAnalyzedDocumentSink
{
    Task SaveAsync(SourceDocument document, string modelVersion, string json, CancellationToken cancellationToken);
}
