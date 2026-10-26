using AlgoTrader.MachineLearning;

namespace AlgoTrader.Fundamental.Features;

public static class CorporateFlowNormalizer
{
    public static FundamentalFactVersion[] Normalize(FundamentalFactVersion[] eligible)
    {
        var output = eligible.ToList();
        foreach (var group in eligible.Where(fact => fact.PeriodStart.HasValue)
            .GroupBy(fact => (fact.Issuer, fact.Concept, fact.Unit, fact.PeriodStart)))
        {
            var cumulative = group.OrderBy(fact => fact.PeriodEnd).ToArray();
            foreach (var current in cumulative)
            {
                var previous = cumulative.LastOrDefault(fact => current.PeriodEnd.DayNumber - fact.PeriodEnd.DayNumber is >= 75 and <= 125);
                if (previous is null)
                {
                    continue;
                }
                var start = previous.PeriodEnd.AddDays(1);
                if (output.Any(fact => fact.Issuer == current.Issuer && fact.Concept == current.Concept
                    && fact.Unit == current.Unit && fact.PeriodStart == start && fact.PeriodEnd == current.PeriodEnd))
                {
                    continue;
                }
                output.Add(current with
                {
                    PeriodStart = start,
                    Value = current.Value - previous.Value,
                    AvailableFrom = current.AvailableFrom > previous.AvailableFrom ? current.AvailableFrom : previous.AvailableFrom,
                    FirstObservedAt = current.FirstObservedAt > previous.FirstObservedAt ? current.FirstObservedAt : previous.FirstObservedAt,
                    Version = "difference:" + current.Version + ":" + previous.Version,
                    SourceHash = MlContentIdentity.Compute(new[] { current, previous })
                });
            }
        }
        return output.ToArray();
    }
}
