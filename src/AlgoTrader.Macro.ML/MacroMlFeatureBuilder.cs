using AlgoTrader.Domain;

namespace AlgoTrader.Macro.ML;

public sealed class MacroMlFeatureBuilder
{
    public static IReadOnlyList<string> FeatureNames
    {
        get;
    } = Array.AsReadOnly(new[]
    {
        "FedFunds.Value", "FedFunds.Present", "FedFundsChange3m.Value", "FedFundsChange3m.Present",
        "InflationYoY.Value", "InflationYoY.Present", "InflationChange3m.Value", "InflationChange3m.Present",
        "Unemployment.Value", "Unemployment.Present", "UnemploymentChange3m.Value", "UnemploymentChange3m.Present"
    });

    private readonly NativeMacroVintage[] _vintages;

    public MacroMlFeatureBuilder(NativeMacroVintage[] vintages)
    {
        if (vintages is null || vintages.Any(row => row is null || string.IsNullOrWhiteSpace(row.VersionId)
            || string.IsNullOrWhiteSpace(row.Source) || row.Series is not ("FEDFUNDS" or "CPIAUCSL" or "UNRATE")
            || !double.IsFinite(row.Value) || row.ObservationDate.Day != 1
            || row.ObservationDate > DateOnly.FromDateTime(row.AvailableAtUtc.UtcDateTime) || row.RecordedAtUtc < row.AvailableAtUtc))
        {
            throw new ArgumentException("Dated monthly FRED vintages with actual capture provenance are required.");
        }
        _vintages = vintages.Distinct().ToArray();
    }

    public MacroMlFeatures Build(string symbol, DateTimeOffset decision, MacroMlOptions options)
    {
        options.Validate();
        var admissible = _vintages.Where(row => row.AvailableAtUtc < decision
            && (options.KnowledgeMode == "HistoricalReconstruction" || row.RecordedAtUtc < decision)).ToArray();
        var groups = admissible.GroupBy(row => (row.Series, row.ObservationDate)).ToArray();
        var selected = groups.Select(group =>
        {
            // Compute the maximum once per observation, not once per historical revision.
            var latestAt = group.Max(row => row.AvailableAtUtc);
            var latest = group.Where(row => row.AvailableAtUtc == latestAt).ToArray();
            if (latest.Select(row => row.Value).Distinct().Count() > 1)
            {
                throw new ArgumentException("Conflicting macro values at the same latest vintage cannot be resolved by input order.");
            }
            return latest.OrderBy(row => row.VersionId, StringComparer.Ordinal).First();
        }).ToArray();
        var values = new List<float>();
        var dependencies = new HashSet<string>();
        foreach (var series in new[] { "FEDFUNDS", "CPIAUCSL", "UNRATE" })
        {
            var rows = selected.Where(row => row.Series == series).ToDictionary(row => row.ObservationDate);
            var latest = rows.Values.MaxBy(row => row.ObservationDate);
            var fresh = latest is not null && (decision.UtcDateTime.Date - latest.ObservationDate.ToDateTime(TimeOnly.MinValue)).TotalDays <= options.MaximumAgeDays;
            NativeMacroVintage? Previous(int months) => latest is null ? null : rows.GetValueOrDefault(latest.ObservationDate.AddMonths(-months));
            void Add(double? value, params NativeMacroVintage?[] sources)
            {
                var present = fresh && value.HasValue && double.IsFinite(value.Value) && float.IsFinite((float)value.Value);
                values.Add(present ? (float)value!.Value : 0);
                values.Add(present ? 1 : 0);
                if (present)
                {
                    foreach (var source in sources.OfType<NativeMacroVintage>())
                    {
                        dependencies.Add(source.VersionId + ":" + source.Source);
                    }
                }
            }
            if (series == "CPIAUCSL")
            {
                var previous = Previous(12);
                var older = Previous(3);
                var baseOlder = Previous(15);
                double? inflation = latest is not null && previous?.Value > 0 ? latest.Value / previous.Value - 1 : null;
                Add(inflation, latest, previous);
                Add(inflation.HasValue && older is not null && baseOlder?.Value > 0 ? inflation - (older.Value / baseOlder.Value - 1) : null,
                    latest, previous, older, baseOlder);
            }
            else
            {
                var previous = Previous(3);
                Add(latest?.Value, latest);
                Add(latest is not null && previous is not null ? latest.Value - previous.Value : null, latest, previous);
            }
        }
        var result = new MacroMlFeatures(string.Empty, symbol, decision, options.SchemaId, values.ToArray(), dependencies.OrderBy(value => value, StringComparer.Ordinal).ToArray());
        result = result with
        {
            Id = MacroMlFeatures.ComputeId(result)
        };
        result.Validate();
        return result;
    }
}
