using AlgoTrader.Application.Ports;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public sealed class FederatedDocumentCatalogReader(IReadOnlyDictionary<string, IDocumentCatalogReader> readers) : IDocumentCatalogReader
{
    public async Task<DocumentCatalogPage> ReadAsync(DocumentCatalogQuery query, CancellationToken cancellationToken)
    {
        query.Validate();
        cancellationToken.ThrowIfCancellationRequested();
        if (query.Cursor is not null)
        {
            query = query with
            {
                AsOfUtc = new(DocumentCatalogCursor.Decode(query.Cursor).AsOfTicks, TimeSpan.Zero)
            };
        }
        if (query.Scope is not null && !readers.ContainsKey(query.Scope))
        {
            throw new ArgumentException("Document scope is unavailable");
        }
        var entries = new List<DocumentCatalogEntry>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        var total = 0;
        var ownerHasMore = false;
        foreach (var pair in readers.Where(pair => query.Scope is null || pair.Key == query.Scope))
        {
            // Each owner contributes at most the global prefix required for this bounded metadata page.
            var page = await pair.Value.ReadAsync(query with
            {
                Scope = pair.Key,
                Offset = 0,
                Limit = query.Offset + query.Limit
            }, cancellationToken);
            total = checked(total + page.Total);
            ownerHasMore |= page.HasMore;
            foreach (var count in page.QualityCounts)
            {
                counts[count.Key] = checked(counts.GetValueOrDefault(count.Key) + count.Value);
            }
            entries.AddRange(page.Documents.Select(entry => entry with { Scope = pair.Key }));
        }
        var documents = entries.OrderByDescending(entry => entry.AvailableAt)
            .ThenBy(entry => entry.Scope, StringComparer.Ordinal).ThenBy(entry => entry.VersionId, StringComparer.Ordinal)
            .Skip(query.Offset).Take(query.Limit).ToArray();
        var more = ownerHasMore || entries.Count > query.Offset + query.Limit;
        var last = documents.LastOrDefault();
        var next = more && last is not null
            ? new DocumentCatalogCursor(last.AvailableAt.UtcTicks, last.Scope, last.VersionId, query.AsOfUtc.UtcTicks).Encode() : null;
        return new(documents, total, query.Offset, query.Limit, counts, more, next);
    }
}
