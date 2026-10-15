using System.Runtime.CompilerServices;
using AlgoTrader.Domain;
using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public sealed class FederatedResearchArchive(IResearchArchive primary, IReadOnlyList<IResearchArchive> additional) : IResearchArchive
{
    // Scope initialization remains owned by the host; writes and primary initialization target News.
    public Task InitializeAsync(CancellationToken cancellationToken) => primary.InitializeAsync(cancellationToken);
    public Task SaveAsync(DocumentSnapshot snapshot, CancellationToken cancellationToken) => primary.SaveAsync(snapshot, cancellationToken);
    public Task SaveAnalyzedAsync(string id, SourceDocument document, EvidenceClaim[] claims, CancellationToken cancellationToken) =>
        primary.SaveAnalyzedAsync(id, document, claims, cancellationToken);

    private async Task<Dictionary<string, (ArchiveDocumentIdentity Identity, IResearchArchive Owner)>> ReadIndexAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        if (from > to)
        {
            throw new ArgumentException("Invalid research window");
        }
        cancellationToken.ThrowIfCancellationRequested();
        var index = new Dictionary<string, (ArchiveDocumentIdentity Identity, IResearchArchive Owner)>(StringComparer.Ordinal);
        foreach (var archive in new[] { primary }.Concat(additional))
        {
            await foreach (var identity in archive.ReadIdentitiesAsync(from, to, cancellationToken))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (identity.FirstSeenAt < from || identity.FirstSeenAt > to)
                {
                    throw new InvalidDataException("Archive identity is outside the requested window.");
                }
                if (index.TryGetValue(identity.Id, out var found))
                {
                    if (found.Identity != identity)
                    {
                        throw new InvalidDataException("Cross-domain document identity has conflicting content or metadata.");
                    }
                }
                else
                {
                    index.Add(identity.Id, (identity, archive));
                }
            }
        }
        return index;
    }

    public async IAsyncEnumerable<ArchiveDocumentIdentity> ReadIdentitiesAsync(DateTimeOffset from, DateTimeOffset to,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var index = await ReadIndexAsync(from, to, cancellationToken);
        foreach (var row in index.Values.OrderBy(row => row.Identity.Id, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return row.Identity;
        }
    }

    public async Task<ResearchDocument[]> ReadDocumentsAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (ids.Count > 100000 || ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
        {
            throw new ArgumentException("Invalid exact document identities.");
        }
        var documents = new Dictionary<string, ResearchDocument>(StringComparer.Ordinal);
        foreach (var archive in new[] { primary }.Concat(additional))
        {
            foreach (var document in await archive.ReadDocumentsAsync(ids, cancellationToken))
            {
                if (documents.TryGetValue(document.Id, out var found)
                    && ArchiveDocumentIdentity.Create(found) != ArchiveDocumentIdentity.Create(document))
                {
                    throw new InvalidDataException("Cross-domain document identity has conflicting content or metadata.");
                }
                documents[document.Id] = document;
            }
        }
        return ids.Where(documents.ContainsKey).Select(id => documents[id]).ToArray();
    }

    public async Task<ArchiveDataset> ReadWindowAsync(DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken)
    {
        if (from > to || limit is < 1 or > 100000)
        {
            throw new ArgumentException("Invalid research window");
        }
        var index = await ReadIndexAsync(from, to, cancellationToken);
        var selected = index.Values.Where(row => !row.Identity.MetadataOnly)
            .GroupBy(row => (row.Identity.FirstSeenAt.UtcDateTime.Year, row.Identity.FirstSeenAt.UtcDateTime.Month))
            .SelectMany(month => month.OrderBy(row => row.Identity.FirstSeenAt).ThenBy(row => row.Identity.Id, StringComparer.Ordinal)
                .Select((row, rank) => new { Row = row, Rank = rank, Month = month.Key }))
            .OrderBy(row => row.Rank).ThenBy(row => row.Month.Year).ThenBy(row => row.Month.Month)
            .ThenBy(row => row.Row.Identity.Id, StringComparer.Ordinal).Take(limit).Select(row => row.Row).ToArray();
        var hydrated = new Dictionary<string, ResearchDocument>(StringComparer.Ordinal);
        foreach (var owner in selected.GroupBy(row => row.Owner, (IEqualityComparer<IResearchArchive>)ReferenceEqualityComparer.Instance))
        {
            var expected = owner.ToDictionary(row => row.Identity.Id, row => row.Identity, StringComparer.Ordinal);
            foreach (var document in await owner.Key.ReadDocumentsAsync(expected.Keys.ToArray(), cancellationToken))
            {
                if (!expected.TryGetValue(document.Id, out var identity) || identity != ArchiveDocumentIdentity.Create(document)
                    || !hydrated.TryAdd(document.Id, document))
                {
                    throw new InvalidDataException("Archive document changed between identity selection and content hydration.");
                }
            }
        }
        if (hydrated.Count != selected.Length)
        {
            throw new InvalidDataException("Selected archive content is no longer retained.");
        }
        var documents = hydrated.Values.OrderBy(document => document.FirstSeenAt).ThenBy(document => document.Id, StringComparer.Ordinal).ToArray();
        var available = index.Values.Count(row => !row.Identity.MetadataOnly);
        var selectedMonths = documents.Select(document => (document.FirstSeenAt.UtcDateTime.Year, document.FirstSeenAt.UtcDateTime.Month)).ToHashSet();
        var startMonth = new DateTime(from.UtcDateTime.Year, from.UtcDateTime.Month, 1);
        var monthCount = (to.UtcDateTime.Year - startMonth.Year) * 12 + to.UtcDateTime.Month - startMonth.Month + 1;
        var emptyMonths = Enumerable.Range(0, monthCount).Select(offset => startMonth.AddMonths(offset))
            .Where(month => !selectedMonths.Contains((month.Year, month.Month)))
            .Select(month => month.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return new(documents, new(available, documents.Length, emptyMonths, available > documents.Length,
            index.Values.Count(row => row.Identity.MetadataOnly)));
    }
}
