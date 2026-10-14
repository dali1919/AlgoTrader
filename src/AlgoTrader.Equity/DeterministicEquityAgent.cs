using AlgoTrader.Domain;

namespace AlgoTrader.Equity;

public sealed class DeterministicEquityAgent(IEquityEvidenceReader reader) : IEquityAgent
{
    public async Task<EquityResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        var inputs = await reader.ReadAsync(context, cancellationToken);
        return Compute(context, inputs);
    }

    public static EquityResult Compute(AnalysisContext context, CorporateReportSource[] inputs)
    {
        context = AnalysisContractIntegrity.Canonicalize(context);
        if (context.Scope.Length != 1)
        {
            throw new ArgumentException("Equity analysis requires exactly one SEC issuer scope.");
        }
        var issuer = context.Scope[0];
        var metrics = new List<AnalysisMetric>();
        var evidence = new List<EquityMetricEvidence>();
        var warnings = new List<string>();
        var cutoff = DateOnly.FromDateTime(context.AsOfUtc.UtcDateTime);
        var admissible = inputs.Where(x => x.IssuerId == issuer && x.Status == "complete" && x.PublishedAtUtc <= context.AsOfUtc
            && (context.TemporalMode != "StrictObservedAsOf" || x.RecordedAtUtc <= context.AsOfUtc)).ToArray();
        var report = admissible.Where(x => x.Form is "10-K" or "10-K/A" or "20-F" or "20-F/A" or "40-F" or "40-F/A")
            .OrderByDescending(x => AnnualPeriodEnd(x, cutoff))
            .ThenByDescending(x => x.PublishedAtUtc).ThenBy(x => x.Id, StringComparer.Ordinal).FirstOrDefault();
        if (report is null)
        {
            warnings.Add(admissible.Length == 0 ? "admissible complete official filing missing" :
                "annual reported method does not support quarterly/TTM filings");
        }
        var facts = report?.Facts.Where(f => f.Taxonomy == "us-gaap" && f.Accession == report.Accession
            && f.Value is not null && f.EndDate <= DateOnly.FromDateTime(context.AsOfUtc.UtcDateTime)
            && f.FiledDate <= DateOnly.FromDateTime(context.AsOfUtc.UtcDateTime)).ToArray() ?? [];
        var annual = facts.Where(f => f.StartDate is not null && f.EndDate.DayNumber - f.StartDate.Value.DayNumber is >= 329 and <= 379).ToArray();
        var end = report is null ? DateOnly.MinValue : AnnualPeriodEnd(report, cutoff);
        annual = annual.Where(f => f.EndDate == end).ToArray();
        var income = Unique(annual, ["NetIncomeLoss"]);
        var revenue = Unique(annual, ["RevenueFromContractWithCustomerExcludingAssessedTax", "Revenues", "SalesRevenueNet"]);
        var shares = Unique(annual, ["WeightedAverageNumberOfDilutedSharesOutstanding"]);
        Ratio("net_margin", income, revenue, "percent", 100, true);
        Ratio("diluted_eps", income, shares, income is null ? "currency/share" : income.Unit + "/share", 1, false);
        var equity = Unique(facts.Where(f => f.StartDate is null && f.EndDate == end).ToArray(), ["StockholdersEquity"]);
        var outstanding = Unique(facts.Where(f => f.StartDate is null && f.EndDate == end).ToArray(), ["CommonStockSharesOutstanding"]);
        Ratio("book_value_per_share", equity, outstanding, equity is null ? "currency/share" : equity.Unit + "/share", 1, false);
        metrics.Add(new("price_earnings", null, "multiple", "unavailable-without-proven-issuer-currency-share-class-mapping-v1"));
        warnings.Add("price_earnings: native price currency and issuer/share-class mapping required");
        return new(null, metrics.ToArray(), warnings.ToArray(), evidence.ToArray(), issuer);

        void Ratio(string name, CorporateFact? numerator, CorporateFact? denominator, string unit, double factor, bool sameCurrency)
        {
            var compatible = numerator is not null && denominator is not null && denominator.Value > 0
                && numerator.StartDate == denominator.StartDate && numerator.EndDate == denominator.EndDate
                && numerator.Unit.Length == 3 && numerator.Unit.All(c => c is >= 'A' and <= 'Z')
                && (sameCurrency ? numerator.Unit == denominator.Unit : denominator.Unit == "shares");
            double? value = compatible ? (double)numerator!.Value! / (double)denominator!.Value! * factor : null;
            if (value is not null && !double.IsFinite(value.Value))
            {
                value = null;
            }
            metrics.Add(new(name, value, unit, "annual-reported-period-matched-positive-denominator-v1"));
            if (value is null)
            {
                warnings.Add(name + ": compatible unambiguous facts and positive denominator required");
            }
            else
            {
                evidence.Add(new(name, report!.Id, [numerator!.EvidencePath, denominator!.EvidencePath]));
            }
        }
    }

    private static DateOnly AnnualPeriodEnd(CorporateReportSource report, DateOnly cutoff)
    {
        // Nullable values still identify the reporting period; comparatives cannot replace missing current facts.
        return report.Facts.Where(f => f.Taxonomy == "us-gaap" && f.Accession == report.Accession
            && f.StartDate is not null && f.EndDate <= cutoff && f.FiledDate <= cutoff
            && f.EndDate.DayNumber - f.StartDate.Value.DayNumber is >= 329 and <= 379)
            .Select(f => f.EndDate).DefaultIfEmpty().Max();
    }

    private static CorporateFact? Unique(CorporateFact[] facts, string[] names)
    {
        foreach (var name in names)
        {
            var values = facts.Where(f => f.Name == name).OrderBy(f => f.EvidencePath, StringComparer.Ordinal).ToArray();
            if (values.Length == 0)
            {
                continue;
            }
            return values.Select(f => (f.Value, f.Unit, f.StartDate, f.EndDate)).Distinct().Count() == 1 ? values[0] : null;
        }
        return null;
    }
}
