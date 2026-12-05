namespace AlgoTrader.Fundamental.Features;

internal static class CorporateTrailingFlow
{
    internal static (double Value, FundamentalFactVersion[] Dependencies)? Build(
        FundamentalFactVersion[] reported, string concept, DateOnly end)
    {
        var facts = reported.Where(fact => fact.Concept == concept && fact.Unit == "USD"
            && fact.PeriodStart.HasValue).ToArray();
        var candidates = new List<(double Value, FundamentalFactVersion[] Dependencies)>();
        foreach (var current in facts.Where(fact => fact.PeriodEnd == end
            && end.DayNumber - fact.PeriodStart!.Value.DayNumber is >= 75 and <= 305))
        {
            foreach (var annual in facts.Where(fact => fact.PeriodEnd.AddDays(1) == current.PeriodStart
                && fact.PeriodEnd.DayNumber - fact.PeriodStart!.Value.DayNumber is >= 350 and <= 380))
            {
                var comparable = facts.Where(fact => fact.PeriodStart == annual.PeriodStart
                    && fact.PeriodEnd < annual.PeriodEnd
                    && end.DayNumber - fact.PeriodEnd.DayNumber is >= 350 and <= 380
                    && Math.Abs((end.DayNumber - current.PeriodStart!.Value.DayNumber)
                        - (fact.PeriodEnd.DayNumber - fact.PeriodStart!.Value.DayNumber)) <= 8).ToArray();
                if (comparable.Length != 1)
                {
                    continue;
                }
                var previous = comparable[0];
                var days = annual.PeriodEnd.DayNumber - annual.PeriodStart!.Value.DayNumber
                    + end.DayNumber - current.PeriodStart!.Value.DayNumber
                    - previous.PeriodEnd.DayNumber + previous.PeriodStart!.Value.DayNumber + 1;
                var value = annual.Value + current.Value - previous.Value;
                if (days is >= 350 and <= 380 && double.IsFinite(value))
                {
                    candidates.Add((value, [annual, current, previous]));
                }
            }
        }
        // Competing fiscal bridges are not resolved by input order or favorable values.
        return candidates.Count == 1 ? candidates[0] : null;
    }
}
