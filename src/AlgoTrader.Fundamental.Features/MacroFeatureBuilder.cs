namespace AlgoTrader.Fundamental.Features;

public sealed class MacroFeatureBuilder
{
    public FundamentalFeatureSnapshot Build(string symbol, DateTimeOffset decision,
        FundamentalFactVersion[] facts, FundamentalKnowledgeMode mode, int maximumAgeDays = 100)
    {
        if (maximumAgeDays < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumAgeDays));
        }
        var eligible = FundamentalAsOfReader.Read(facts, "US-MACRO", decision, mode);
        var dependencies = new List<FundamentalFactVersion>();
        var values = new List<double?>();
        var ages = new List<double>();
        foreach (var series in new[] { "FEDFUNDS", "CPIAUCSL", "UNRATE" })
        {
            var observations = eligible.Where(fact => fact.Concept == series).OrderBy(fact => fact.PeriodEnd).ToArray();
            var latest = observations.LastOrDefault();
            var age = latest is null ? maximumAgeDays + 1 : (decision.Date - latest.PeriodEnd.ToDateTime(TimeOnly.MinValue)).TotalDays;
            double? Feature(int months, bool ratio)
            {
                if (latest is null || age > maximumAgeDays)
                {
                    return null;
                }
                var previous = observations.LastOrDefault(fact => fact.PeriodEnd == latest.PeriodEnd.AddMonths(-months));
                if (previous is null || previous.Unit != latest.Unit || ratio && previous.Value <= 0)
                {
                    return null;
                }
                dependencies.Add(previous);
                return ratio ? latest.Value / previous.Value - 1 : latest.Value - previous.Value;
            }
            if (latest is not null && age <= maximumAgeDays)
            {
                dependencies.Add(latest);
            }
            values.Add(series == "CPIAUCSL" ? Feature(12, true) : latest is not null && age <= maximumAgeDays ? latest.Value : null);
            if (series == "CPIAUCSL")
            {
                var older = latest is null ? null : observations.LastOrDefault(fact => fact.PeriodEnd == latest.PeriodEnd.AddMonths(-3));
                var baseOlder = latest is null ? null : observations.LastOrDefault(fact => fact.PeriodEnd == latest.PeriodEnd.AddMonths(-15));
                double? change = null;
                if (values[^1].HasValue && older is not null && baseOlder is not null
                    && older.Unit == latest?.Unit && baseOlder.Unit == latest?.Unit && baseOlder.Value > 0)
                {
                    dependencies.Add(older);
                    dependencies.Add(baseOlder);
                    change = values[^1] - (older.Value / baseOlder.Value - 1);
                }
                values.Add(change);
            }
            else
            {
                values.Add(Feature(3, false));
            }
            ages.Add(age);
            ages.Add(age);
        }
        var snapshot = new FundamentalFeatureSnapshot(string.Empty, symbol, decision, "Macro-US-Minimal-v1",
            ["FedFunds", "FedFundsChange3m", "InflationYoY", "InflationChange3m", "Unemployment", "UnemploymentChange3m"],
            values.ToArray(), ages.ToArray(), mode, dependencies.Distinct().OrderBy(fact => fact.Concept)
                .ThenBy(fact => fact.PeriodEnd).ToArray());
        return snapshot with
        {
            Id = FundamentalFeatureSnapshot.ComputeId(snapshot)
        };
    }
}
