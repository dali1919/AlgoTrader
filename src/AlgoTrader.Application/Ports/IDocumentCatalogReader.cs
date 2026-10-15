using AlgoTrader.Domain;

namespace AlgoTrader.Application.Ports;

public interface IDocumentCatalogReader
{
    Task<DocumentCatalogPage> ReadAsync(DocumentCatalogQuery query, CancellationToken cancellationToken);
}
