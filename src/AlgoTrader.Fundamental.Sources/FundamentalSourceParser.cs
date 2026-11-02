using System.Globalization;
using System.Text.Json;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Fundamental.Sources;

public static class FundamentalSourceParser
{
    private static readonly IReadOnlyDictionary<string, string[]> Tags = new Dictionary<string, string[]>
    {
        ["Revenue"] = ["RevenueFromContractWithCustomerExcludingAssessedTax", "SalesRevenueNet", "Revenues", "SalesRevenueGoodsNet", "RegulatedAndUnregulatedOperatingRevenue"],
        ["OperatingIncome"] = ["OperatingIncomeLoss"],
        ["NetIncome"] = ["NetIncomeLoss"],
        ["NetIncomeConsolidated"] = ["ProfitLoss"],
        ["NetIncomeMinority"] = ["NetIncomeLossAttributableToNoncontrollingInterest"],
        ["OperatingCashFlow"] = ["NetCashProvidedByUsedInOperatingActivities"],
        ["OperatingCashFlowContinuing"] = ["NetCashProvidedByUsedInOperatingActivitiesContinuingOperations"],
        ["OperatingCashFlowDiscontinued"] = ["CashProvidedByUsedInOperatingActivitiesDiscontinuedOperations"],
        ["Assets"] = ["Assets"],
        ["DebtCurrent"] = ["LongTermDebtCurrent"],
        ["DebtNoncurrent"] = ["LongTermDebtNoncurrent"],
        ["LongTermDebtTotal"] = ["LongTermDebt"],
        ["CommercialPaper"] = ["CommercialPaper"],
        ["ShortTermBorrowings"] = ["ShortTermBorrowings"]
    };

    public static FundamentalFactVersion[] ParseAlfred(string csv, string series, DateOnly vintage,
        DateTimeOffset observedAt, string sourceHash)
    {
        var lines = csv.TrimStart('\uFEFF').Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2 || lines[0] != $"observation_date,{series}_{vintage:yyyyMMdd}")
        {
            throw new ArgumentException("The retained ALFRED response must explicitly match the requested vintage.");
        }
        var available = AfterSourceDate(vintage, "America/Chicago");
        var facts = new List<FundamentalFactVersion>();
        foreach (var line in lines.Skip(1))
        {
            var cells = line.Split(',');
            if (cells.Length != 2)
            {
                throw new ArgumentException("A two-column vintage CSV is required.");
            }
            var date = DateOnly.ParseExact(cells[0], "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (cells[1] is "." or "")
            {
                continue;
            }
            var value = double.Parse(cells[1], CultureInfo.InvariantCulture);
            if (!double.IsFinite(value) || date > vintage)
            {
                throw new ArgumentException("Finite observations no later than the requested vintage are required.");
            }
            facts.Add(new("US-MACRO", series, "native-level", null, date, value, available, observedAt,
                $"{series}:{vintage:yyyy-MM-dd}:{date:yyyy-MM-dd}", sourceHash));
        }
        return facts.ToArray();
    }

    public static FundamentalFactVersion[] ParseSec(string json, string cik, DateTimeOffset observedAt,
        string sourceHash, string[]? debtComponents = null, string[]? reviewedDebtTotalAccessions = null)
    {
        if (reviewedDebtTotalAccessions is not null
            && (reviewedDebtTotalAccessions.Any(string.IsNullOrWhiteSpace)
                || reviewedDebtTotalAccessions.Distinct().Count() != reviewedDebtTotalAccessions.Length))
        {
            throw new ArgumentException("Distinct reviewed debt-total accessions are required.");
        }
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var identity = root.GetProperty("cik");
        string? reportedCik = null;
        if (identity.ValueKind == JsonValueKind.Number && identity.TryGetInt64(out var number) && number >= 0)
        {
            reportedCik = number.ToString(CultureInfo.InvariantCulture);
        }
        else if (identity.ValueKind == JsonValueKind.String)
        {
            reportedCik = identity.GetString();
        }
        if (cik.Length != 10 || cik.Any(character => !char.IsAsciiDigit(character))
            || reportedCik is null || reportedCik.Length is < 1 or > 10
            || reportedCik.Any(character => !char.IsAsciiDigit(character)) || reportedCik.PadLeft(10, '0') != cik)
        {
            throw new ArgumentException("SEC facts must match the stable issuer CIK.");
        }
        var taxonomy = root.GetProperty("facts").GetProperty("us-gaap");
        var facts = new List<FundamentalFactVersion>();
        foreach (var mapping in Tags)
        {
            var candidates = new List<(int Rank, FundamentalFactVersion Fact)>();
            for (var rank = 0; rank < mapping.Value.Length; rank++)
            {
                if (!taxonomy.TryGetProperty(mapping.Value[rank], out var concept)
                    || !concept.GetProperty("units").TryGetProperty("USD", out var units))
                {
                    continue;
                }
                foreach (var row in units.EnumerateArray())
                {
                    if (row.GetProperty("form").GetString() is not ("10-K" or "10-Q" or "10-K/A" or "10-Q/A"))
                    {
                        continue;
                    }
                    var start = row.TryGetProperty("start", out var from) ? DateOnly.Parse(from.GetString()!, CultureInfo.InvariantCulture) : (DateOnly?)null;
                    var end = DateOnly.Parse(row.GetProperty("end").GetString()!, CultureInfo.InvariantCulture);
                    var filed = DateOnly.Parse(row.GetProperty("filed").GetString()!, CultureInfo.InvariantCulture);
                    var accession = row.GetProperty("accn").GetString() ?? throw new ArgumentException("Missing accession.");
                    var value = row.GetProperty("val").GetDouble();
                    if (!double.IsFinite(value) || start > end || end > filed)
                    {
                        throw new ArgumentException("Invalid SEC fact period or value.");
                    }
                    candidates.Add((rank, new(cik, mapping.Key, "USD", start, end, value,
                        AfterSourceDate(filed, "America/New_York"), observedAt, accession, sourceHash)));
                }
            }
            foreach (var group in candidates.GroupBy(item => (item.Fact.PeriodStart, item.Fact.PeriodEnd, item.Fact.Version)))
            {
                var priority = group.Min(item => item.Rank);
                var selected = group.Where(item => item.Rank == priority).Select(item => item.Fact).Distinct().ToArray();
                if (selected.Length != 1)
                {
                    throw new ArgumentException("Ambiguous same-accession SEC fact; mapping review is required.");
                }
                facts.Add(selected[0]);
            }
        }
        // ProfitLoss includes noncontrolling interests and is not an alias for parent
        // income. Subtract the explicitly reported signed minority share only when
        // both components describe the exact period in the same filing.
        foreach (var group in facts.Where(fact => fact.PeriodStart.HasValue
            && fact.Concept is "NetIncomeConsolidated" or "NetIncomeMinority")
            .GroupBy(fact => (fact.PeriodStart, fact.PeriodEnd, fact.Version)).ToArray())
        {
            if (group.Select(fact => fact.Concept).Distinct().Count() == 2
                && !facts.Any(fact => fact.Concept == "NetIncome" && fact.PeriodStart == group.Key.PeriodStart
                    && fact.PeriodEnd == group.Key.PeriodEnd && fact.Version == group.Key.Version))
            {
                var total = group.Single(fact => fact.Concept == "NetIncomeConsolidated");
                var minority = group.Single(fact => fact.Concept == "NetIncomeMinority");
                facts.Add(total with
                {
                    Concept = "NetIncome",
                    Value = total.Value - minority.Value,
                    AvailableFrom = group.Max(fact => fact.AvailableFrom),
                    FirstObservedAt = group.Max(fact => fact.FirstObservedAt),
                    SourceHash = MlContentIdentity.Compute(group.OrderBy(fact => fact.Concept).ToArray())
                });
            }
        }
        // Continuing cash flow is not an alias for total cash flow. Reconstruct only
        // when both signed components exist for the exact period in the same filing.
        foreach (var group in facts.Where(fact => fact.PeriodStart.HasValue
            && fact.Concept is "OperatingCashFlowContinuing" or "OperatingCashFlowDiscontinued")
            .GroupBy(fact => (fact.PeriodStart, fact.PeriodEnd, fact.Version)).ToArray())
        {
            if (group.Select(fact => fact.Concept).Distinct().Count() == 2
                && !facts.Any(fact => fact.Concept == "OperatingCashFlow" && fact.PeriodStart == group.Key.PeriodStart
                    && fact.PeriodEnd == group.Key.PeriodEnd && fact.Version == group.Key.Version))
            {
                facts.Add(group.First() with
                {
                    Concept = "OperatingCashFlow",
                    Value = group.Sum(fact => fact.Value),
                    AvailableFrom = group.Max(fact => fact.AvailableFrom),
                    FirstObservedAt = group.Max(fact => fact.FirstObservedAt),
                    SourceHash = MlContentIdentity.Compute(group.OrderBy(fact => fact.Concept).ToArray())
                });
            }
        }
        if (debtComponents is not null)
        {
            if (debtComponents.Length == 0 || debtComponents.Distinct().Count() != debtComponents.Length
                || debtComponents.Any(component => !Tags.ContainsKey(component)))
            {
                throw new ArgumentException("Distinct explicitly mapped debt components are required.");
            }
            var allowReportedTotal = debtComponents.Length == 3 && debtComponents.Contains("DebtCurrent")
                && debtComponents.Contains("DebtNoncurrent") && debtComponents.Contains("ShortTermBorrowings");
            foreach (var group in facts.Where(fact => fact.PeriodStart is null
                && (debtComponents.Contains(fact.Concept) || allowReportedTotal && fact.Concept == "LongTermDebtTotal"))
                .GroupBy(fact => (fact.PeriodEnd, fact.Version)).ToArray())
            {
                var selected = group.Where(fact => debtComponents.Contains(fact.Concept)).ToArray();
                if (selected.Length != debtComponents.Length)
                {
                    // LongTermDebt already includes current maturities and excludes capital
                    // leases. Use it instead of the split, never in addition to that split.
                    // Missing short-term borrowings remain unknown, including when commercial
                    // paper or a debt-and-lease aggregate is available.
                    // Taxonomy names alone do not prove a disjoint total: issuer filings
                    // can include current maturities in ShortTermBorrowings or include
                    // leases in LongTermDebt. Require an explicit filing review.
                    var reviewed = reviewedDebtTotalAccessions?.Contains(group.Key.Version) == true;
                    var total = allowReportedTotal && reviewed
                        ? group.SingleOrDefault(fact => fact.Concept == "LongTermDebtTotal") : null;
                    var shortTerm = group.SingleOrDefault(fact => fact.Concept == "ShortTermBorrowings");
                    if (total is null || shortTerm is null || total.Value < 0 || shortTerm.Value < 0
                        || selected.Any(fact => fact.Concept is "DebtCurrent" or "DebtNoncurrent"
                            && (fact.Value < 0 || fact.Value > total.Value)))
                    {
                        continue;
                    }
                    selected = [total, shortTerm];
                }
                facts.Add(selected[0] with
                {
                    Concept = "Debt",
                    Value = selected.Sum(fact => fact.Value),
                    AvailableFrom = selected.Max(fact => fact.AvailableFrom)
                });
            }
        }
        return facts.OrderBy(fact => fact.Concept).ThenBy(fact => fact.PeriodEnd)
            .ThenBy(fact => fact.PeriodStart).ThenBy(fact => fact.AvailableFrom).ToArray();
    }

    private static DateTimeOffset AfterSourceDate(DateOnly date, string timeZone)
    {
        var midnight = DateTime.SpecifyKind(date.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Unspecified);
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(midnight, TimeZoneInfo.FindSystemTimeZoneById(timeZone)));
    }
}
