using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IDocumentSourceReader
{
    Task<AnalysisDocumentSource> GetDocumentAsync(string versionId, CancellationToken cancellationToken);
}
