namespace AlgoTrader.Domain;

public sealed record DocumentCatalogPage(DocumentCatalogEntry[] Documents, int Total, int Offset, int Limit,
    IReadOnlyDictionary<string, int> QualityCounts)
{
    public bool HasMore => Offset + Documents.Length < Total;
}
