using AlgoTrader.Fundamental.Features;

namespace FundamentalCoverage;

public static class FundamentalCoverageIntervals
{
    public static int[] Boundaries(FundamentalFactVersion[] facts, DateTimeOffset[] decisions, int maximumAgeDays = 180)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentNullException.ThrowIfNull(decisions);
        if (maximumAgeDays < 1 || decisions.Length == 0 || facts.Any(fact => fact is null)
            || decisions.Any(decision => decision.Offset != TimeSpan.Zero)
            || decisions.Zip(decisions.Skip(1)).Any(pair => pair.First >= pair.Second)
            || facts.Select(fact => fact.Issuer).Distinct().Count() > 1)
        {
            throw new ArgumentException("One issuer, strictly ordered UTC decisions and a positive age limit are required.");
        }
        FundamentalAsOfReader.Read(facts, "validation", DateTimeOffset.MinValue, FundamentalKnowledgeMode.HistoricalReconstruction);
        var cuts = new SortedSet<int> { 0, decisions.Length };
        int FirstEligible(DateTimeOffset boundary, bool strict)
        {
            var lower = 0;
            var upper = decisions.Length;
            while (lower < upper)
            {
                var middle = lower + (upper - lower) / 2;
                if (decisions[middle] < boundary || strict && decisions[middle] == boundary)
                {
                    lower = middle + 1;
                }
                else
                {
                    upper = middle;
                }
            }
            return lower;
        }
        // Native reconstruction admits a fact only strictly after its publication boundary.
        foreach (var available in facts.Select(fact => fact.AvailableFrom).Distinct())
        {
            cuts.Add(FirstEligible(available, true));
        }
        // Native CorporateFeatureBuilder measures age by UTC date. Revenue can become
        // stale at midnight even when no new filing arrives. Include every possible end;
        // superseded revenue periods merely create harmless additional evaluation cuts.
        foreach (var end in facts.Where(fact => fact.Concept == "Revenue" && fact.Unit == "USD"
            && fact.PeriodStart.HasValue).Select(fact => fact.PeriodEnd).Distinct())
        {
            var midnight = new DateTimeOffset(end.AddDays(maximumAgeDays + 1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            cuts.Add(FirstEligible(midnight, false));
        }
        return cuts.ToArray();
    }
}
