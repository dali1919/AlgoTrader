using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class FederatedDocumentCatalogReader(IReadOnlyDictionary<string, IDocumentCatalogReader> readers) : IDocumentCatalogReader
{
    public async Task<DocumentCatalogPage> ReadAsync(DocumentCatalogQuery query, CancellationToken cancellationToken)
    {
        query.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        if (query.Scope is not null && !readers.ContainsKey(query.Scope))
        {
            throw new ArgumentException("Document scope is unavailable");
        }
        var entries = new List<DocumentCatalogEntry>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var total = 0;
        foreach (var pair in readers.Where(pair => query.Scope is null || pair.Key == query.Scope))
        {
            // Each owner contributes at most the global prefix required for this bounded metadata page.
            var page = await pair.Value.ReadAsync(query with
            {
                Offset = 0,
                Limit = query.Offset + query.Limit
            }, cancellationToken);
            total = checked(total + page.Total);
            foreach (var count in page.QualityCounts)
            {
                counts[count.Key] = checked(counts.GetValueOrDefault(count.Key) + count.Value);
            }
            entries.AddRange(page.Documents.Select(entry => entry with { Scope = pair.Key }));
        }
        var documents = entries.OrderByDescending(entry => entry.AvailableAt)
            .ThenBy(entry => entry.Scope, StringComparer.Ordinal).ThenBy(entry => entry.VersionId, StringComparer.Ordinal)
            .Skip(query.Offset).Take(query.Limit).ToArray();
        return new(documents, total, query.Offset, query.Limit, counts);
    }
}
