namespace AlgoTrader.Fundamental.Features;

public static class FundamentalAsOfReader
{
    public static FundamentalFactVersion[] Read(IEnumerable<FundamentalFactVersion> facts, string issuer,
        DateTimeOffset decision, FundamentalKnowledgeMode mode)
    {
        ArgumentNullException.ThrowIfNull(facts);
        if (string.IsNullOrWhiteSpace(issuer) || !Enum.IsDefined(mode))
        {
            throw new ArgumentException("A stable issuer and explicit knowledge mode are required.");
        }
        var source = facts.ToArray();
        if (source.Any(fact => fact is null || string.IsNullOrWhiteSpace(fact.Issuer)
            || string.IsNullOrWhiteSpace(fact.Concept) || string.IsNullOrWhiteSpace(fact.Unit)
            || string.IsNullOrWhiteSpace(fact.Version) || string.IsNullOrWhiteSpace(fact.SourceHash)
            || !double.IsFinite(fact.Value) || fact.PeriodStart > fact.PeriodEnd
            || fact.PeriodEnd > DateOnly.FromDateTime(fact.AvailableFrom.UtcDateTime)))
        {
            throw new ArgumentException("Finite, dated source facts and immutable provenance are required.");
        }
        var eligible = source.Where(fact => fact.Issuer == issuer && fact.AvailableFrom < decision
            && (mode == FundamentalKnowledgeMode.HistoricalReconstruction || fact.FirstObservedAt < decision)).Distinct().ToArray();
        if (eligible.GroupBy(fact => (fact.Concept, fact.Unit, fact.PeriodStart, fact.PeriodEnd, fact.Version))
            .Any(group => group.Distinct().Count() > 1))
        {
            throw new ArgumentException("Conflicting source facts cannot be resolved by input order.");
        }
        return eligible.GroupBy(fact => (fact.Concept, fact.Unit, fact.PeriodStart, fact.PeriodEnd))
            .Select(group => group.OrderByDescending(fact => fact.AvailableFrom)
                .ThenByDescending(fact => fact.Version, StringComparer.Ordinal).First())
            .OrderBy(fact => fact.Concept, StringComparer.Ordinal).ThenBy(fact => fact.PeriodEnd)
            .ThenBy(fact => fact.PeriodStart).ThenBy(fact => fact.Unit, StringComparer.Ordinal).ToArray();
    }
}
