namespace AlgoTrader.Fundamental.Features;

public sealed class CorporateFeatureBuilder
{
    public FundamentalFeatureSnapshot Build(string symbol, string issuer, DateTimeOffset decision,
        FundamentalFactVersion[] facts, FundamentalKnowledgeMode mode, int maximumAgeDays = 180,
        string profile = CorporateFeatureProfiles.Nine)
    {
        if (maximumAgeDays < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumAgeDays));
        }
        CorporateFeatureProfiles.Names(profile);
        var reported = FundamentalAsOfReader.Read(facts, issuer, decision, mode);
        var eligible = CorporateFlowNormalizer.Normalize(reported);
        var used = new List<FundamentalFactVersion>();
        var latestRevenue = eligible.Where(fact => fact.Concept == "Revenue" && fact.Unit == "USD" && fact.PeriodStart.HasValue)
            .OrderByDescending(fact => fact.PeriodEnd).FirstOrDefault();
        var end = latestRevenue?.PeriodEnd;
        var age = end is null ? maximumAgeDays + 1 : (decision.Date - end.Value.ToDateTime(TimeOnly.MinValue)).TotalDays;
        double? Stock(string concept, DateOnly at)
        {
            var value = eligible.SingleOrDefault(fact => fact.Concept == concept && fact.Unit == "USD"
                && fact.PeriodStart is null && fact.PeriodEnd == at);
            if (value is not null)
            {
                used.Add(value);
            }
            return value?.Value;
        }
        double? Flow(string concept, DateOnly at)
        {
            double? TrailingBridge()
            {
                var bridge = CorporateTrailingFlow.Build(reported, concept, at);
                if (bridge is null)
                {
                    return null;
                }
                used.AddRange(bridge.Value.Dependencies);
                return bridge.Value.Value;
            }
            var candidates = eligible.Where(fact => fact.Concept == concept && fact.Unit == "USD" && fact.PeriodStart.HasValue).ToArray();
            var annual = candidates.Where(fact => fact.PeriodEnd == at
                && at.DayNumber - fact.PeriodStart!.Value.DayNumber is >= 350 and <= 380).ToArray();
            if (annual.Length == 1)
            {
                used.Add(annual[0]);
                return annual[0].Value;
            }
            // Find a continuous, nonoverlapping cover of four discrete fiscal quarters.
            var quarters = new List<FundamentalFactVersion>();
            var cursor = at;
            for (var quarter = 0; quarter < 4; quarter++)
            {
                var matching = candidates.Where(fact => fact.PeriodEnd == cursor
                    && cursor.DayNumber - fact.PeriodStart!.Value.DayNumber is >= 75 and <= 125).ToArray();
                if (matching.Length != 1)
                {
                    return TrailingBridge();
                }
                quarters.Add(matching[0]);
                cursor = matching[0].PeriodStart!.Value.AddDays(-1);
            }
            if (at.DayNumber - cursor.DayNumber is < 350 or > 380)
            {
                return TrailingBridge();
            }
            used.AddRange(quarters);
            return quarters.Sum(fact => fact.Value);
        }
        double? Divide(double? numerator, double? denominator) => denominator > 0 ? numerator / denominator : null;
        double? QualifiedDebt(DateOnly at)
        {
            var qualification = eligible.SingleOrDefault(fact => fact.Concept == FundamentalFeatureSnapshot.DebtQualificationConcept
                && fact.Unit == "binary" && fact.PeriodStart is null && fact.PeriodEnd == at);
            if (qualification is not null)
            {
                used.Add(qualification);
            }
            var debt = eligible.SingleOrDefault(fact => fact.Concept == "Debt" && fact.Unit == "USD"
                && fact.PeriodStart is null && fact.PeriodEnd == at);
            var assets = eligible.SingleOrDefault(fact => fact.Concept == "Assets" && fact.Unit == "USD"
                && fact.PeriodStart is null && fact.PeriodEnd == at);
            if (qualification?.Value != 1 || debt is null || assets is null || assets.Version != debt.Version
                || debt.Version != qualification.Version
                || debt.SourceHash != qualification.SourceHash)
            {
                return null;
            }
            used.Add(debt);
            return debt.Value;
        }
        var values = new double?[9];
        if (end.HasValue && age <= maximumAgeDays)
        {
            var revenue = Flow("Revenue", end.Value);
            var oldEnd = eligible.Where(fact => fact.Concept == "Revenue" && fact.Unit == "USD"
                && end.Value.DayNumber - fact.PeriodEnd.DayNumber is >= 350 and <= 380)
                .OrderByDescending(fact => fact.PeriodEnd).FirstOrDefault()?.PeriodEnd;
            var oldRevenue = oldEnd.HasValue ? Flow("Revenue", oldEnd.Value) : null;
            var operating = Flow("OperatingIncome", end.Value);
            var oldOperating = oldEnd.HasValue ? Flow("OperatingIncome", oldEnd.Value) : null;
            var income = Flow("NetIncome", end.Value);
            var oldIncome = oldEnd.HasValue ? Flow("NetIncome", oldEnd.Value) : null;
            var cashFlow = Flow("OperatingCashFlow", end.Value);
            var assets = Stock("Assets", end.Value);
            var oldAssets = oldEnd.HasValue ? Stock("Assets", oldEnd.Value) : null;
            var meanAssets = oldAssets.HasValue && assets.HasValue ? (assets + oldAssets) / 2 : null;
            var debt = QualifiedDebt(end.Value);
            values = [oldRevenue > 0 ? revenue / oldRevenue - 1 : null, Divide(operating, revenue),
                Divide(cashFlow, meanAssets), Divide(debt, assets), Divide(income - cashFlow, meanAssets),
                Divide(operating, revenue) - Divide(oldOperating, oldRevenue), Divide(income, revenue),
                oldIncome.HasValue && Math.Abs(oldIncome.Value) > 1e-12 ? (income - oldIncome) / Math.Abs(oldIncome.Value) : null,
                oldAssets > 0 ? assets / oldAssets - 1 : null];
        }
        var snapshot = new FundamentalFeatureSnapshot(string.Empty, symbol, decision, "Corporate-Compact-v2",
            ["RevenueYoY", "OperatingMargin", "CfoToAssets", "DebtToAssets", "Accruals", "MarginChangeYoY", "NetMargin", "NetIncomeYoY", "AssetsGrowthYoY"],
            values, Enumerable.Repeat(age, values.Length).ToArray(), mode,
            used.Distinct().OrderBy(fact => fact.Concept).ThenBy(fact => fact.PeriodEnd).ThenBy(fact => fact.PeriodStart).ToArray());
        var sealedSnapshot = snapshot with
        {
            Id = FundamentalFeatureSnapshot.ComputeId(snapshot)
        };
        return profile == CorporateFeatureProfiles.Eight ? CorporateFeatureProfiles.ProjectEight(sealedSnapshot) : sealedSnapshot;
    }
}
