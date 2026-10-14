using AlgoTrader.Domain;

namespace AlgoTrader.Persistence;

public static class PersistenceScope
{
    public static PersistenceDomain ForContext(AnalysisContext context)
    {
        context = AnalysisContractIntegrity.Canonicalize(context);
        var families = context.Inputs.Select(input => input.Family).ToHashSet(StringComparer.Ordinal);
        if (families.Count == 1 && families.Contains("macro"))
        {
            return PersistenceDomain.Macro;
        }
        if (families.Count == 1 && families.Contains("market"))
        {
            return PersistenceDomain.Risk;
        }
        if (families.Contains("filing") && families.All(family => family is "filing" or "document"))
        {
            return PersistenceDomain.Equity;
        }
        if (families.Count > 0 && families.All(family => family is "news-event" or "document"))
        {
            return PersistenceDomain.News;
        }
        throw new ArgumentException("Select an explicit specialist for this input set; cross-domain aggregation is not implemented.");
    }
}
