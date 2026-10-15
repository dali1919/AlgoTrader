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

    public async Task<ArchiveDataset> ReadWindowAsync(DateTimeOffset from, DateTimeOffset to, int limit, CancellationToken cancellationToken)
    {
        if (from > to || limit is < 1 or > 100000)
        {
            throw new ArgumentException("Invalid research window");
        }
        cancellationToken.ThrowIfCancellationRequested();
        var datasets = new List<ArchiveDataset> { await primary.ReadWindowAsync(from, to, limit, cancellationToken) };
        foreach (var archive in additional)
        {
            datasets.Add(await archive.ReadWindowAsync(from, to, limit, cancellationToken));
        }
        var all = datasets.SelectMany(dataset => dataset.Documents).GroupBy(document => document.Id, StringComparer.Ordinal).ToArray();
        foreach (var group in all)
        {
            if (group.Select(document => document.Text).Distinct(StringComparer.Ordinal).Count() > 1)
            {
                throw new InvalidDataException("Cross-domain document identity has conflicting content.");
            }
        }
        var documents = all.Select(group => group.First()).OrderBy(document => document.FirstSeenAt).ThenBy(document => document.Id, StringComparer.Ordinal).Take(limit).ToArray();
        var duplicateCount = datasets.Sum(dataset => dataset.Documents.Length) - all.Length;
        var available = datasets.Sum(dataset => dataset.Coverage.Available) - duplicateCount;
        var emptyMonths = datasets.Select(dataset => dataset.Coverage.EmptyMonths.AsEnumerable()).Aggregate((left, right) => left.Intersect(right, StringComparer.Ordinal)).ToArray();
        return new(documents, new(available, documents.Length, emptyMonths,
            datasets.Any(dataset => dataset.Coverage.Truncated) || all.Length > limit, datasets.Sum(dataset => dataset.Coverage.MetadataExcluded)));
    }

}
