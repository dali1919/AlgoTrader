using AlgoTrader.Domain;

namespace AlgoTrader.Macro;

public sealed class DeterministicMacroAgent(IMacroEvidenceReader reader) : IMacroAgent
{
    public async Task<MacroResult> RunAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        var inputs = await reader.ReadAsync(context, cancellationToken);
        return Compute(context, inputs);
    }

    public static MacroResult Compute(AnalysisContext context, NativeMacroVintage[] inputs)
    {
        context = AnalysisContractIntegrity.Canonicalize(context);
        var metrics = new List<AnalysisMetric>();
        var evidence = new List<MacroMetricEvidence>();
        var warnings = new List<string>();
        var regime = "unavailable";
        foreach (var series in context.Scope)
        {
            if (series is not ("FEDFUNDS" or "UNRATE" or "CPIAUCSL"))
            {
                warnings.Add(series + ": unsupported series frequency/unit profile");
                continue;
            }
            var admissible = inputs.Where(x => x.Series == series && double.IsFinite(x.Value)
                && x.ObservationDate.Day == 1 && x.ObservationDate <= DateOnly.FromDateTime(context.AsOfUtc.UtcDateTime)
                && x.AvailableAtUtc <= context.AsOfUtc
                && (context.TemporalMode != "StrictObservedAsOf" || x.RecordedAtUtc <= context.AsOfUtc))
                .ToArray();
            var grouped = admissible.GroupBy(x => x.ObservationDate).ToArray();
            var ambiguous = grouped.Any(group =>
            {
                var latestAvailability = group.Max(x => x.AvailableAtUtc);
                return group.Where(x => x.AvailableAtUtc == latestAvailability)
                    .Select(x => x.Value).Distinct().Count() > 1;
            });
            if (ambiguous)
            {
                warnings.Add(series + ": conflicting values at the same vintage availability");
            }
            NativeMacroVintage[] rows = ambiguous ? [] : grouped.Select(group => group.OrderByDescending(x => x.AvailableAtUtc)
                    .ThenBy(x => x.VersionId, StringComparer.Ordinal).First())
                .OrderBy(x => x.ObservationDate).ToArray();
            var unit = series == "CPIAUCSL" ? "index:1982-1984=100" : "percent";
            Add(series + ".level", rows.LastOrDefault()?.Value, unit, "fred-monthly-profile-level-v1", rows.TakeLast(1).ToArray());
            if (rows.Length == 0)
            {
                warnings.Add(series + ": admissible monthly data missing");
            }
            if (series == "CPIAUCSL")
            {
                var months = rows.TakeLast(13).ToArray();
                var contiguous = months.Length == 13 && months[0].Value > 0
                    && months.Select((x, i) => x.ObservationDate == months[0].ObservationDate.AddMonths(i)).All(x => x);
                double? change = contiguous ? (months[^1].Value / months[0].Value - 1) * 100 : null;
                if (change is not null && !double.IsFinite(change.Value))
                {
                    change = null;
                }
                Add(series + ".yoy", change, "percent", "index-change-12-months-13-contiguous-v1", change is null ? [] : months);
                if (change is null)
                {
                    warnings.Add(series + ": thirteen contiguous monthly observations required");
                }
                continue;
            }
            var pair = rows.TakeLast(2).ToArray();
            double? delta = pair.Length == 2 && pair[1].ObservationDate == pair[0].ObservationDate.AddMonths(1)
                ? pair[1].Value - pair[0].Value : null;
            if (delta is not null && !double.IsFinite(delta.Value))
            {
                delta = null;
            }
            Add(series + ".change", delta, "percentage_points", "adjacent-month-level-difference-v1", delta is null ? [] : pair);
            if (delta is null)
            {
                warnings.Add(series + ": two contiguous monthly observations required");
            }
            else if (series == "FEDFUNDS")
            {
                regime = delta > 0 ? "tightening" : delta < 0 ? "easing" : "stable";
            }
        }
        return new(regime, metrics.ToArray(), warnings.ToArray(), evidence.ToArray());

        void Add(string name, double? value, string unit, string method, NativeMacroVintage[] parents)
        {
            metrics.Add(new(name, value, unit, method));
            evidence.Add(new(name, parents.Select(x => x.VersionId).ToArray()));
        }
    }
}
