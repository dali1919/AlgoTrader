using System.Text.Json;
using AlgoTrader.Domain;

namespace AlgoTrader.Aggregation;

public sealed class DeterministicAggregationService(AggregationOptions options) : IAggregationService
{
    public Task<AggregationResult> AggregateAsync(AnalysisContext context, AgentResultEnvelope[] results, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Calculate(context, results, []));
    }

    public AggregationResult Calculate(AnalysisContext context, AgentResultEnvelope[] results, AgentResultEnvelope[] baselines)
    {
        options.Validate();
        context = AnalysisContractIntegrity.Canonicalize(context);
        results = results.Select(AnalysisContractIntegrity.Canonicalize).OrderBy(result => result.Agent, StringComparer.Ordinal).ToArray();
        baselines = baselines.Select(AnalysisContractIntegrity.Canonicalize).ToArray();
        if (results.Length is < 1 or > 4 || results.Any(result => result.Agent == "Aggregation" || result.PayloadSchema != result.Agent + "/2")
            || results.Select(result => result.Agent).Distinct().Count() != results.Length
            || results.Any(result => !SameWindow(context, result.Context))
            || !context.Scope.SequenceEqual(results.SelectMany(result => result.Context.Scope).Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal))
            || baselines.Length > 8 || baselines.Select(result => result.Id).Distinct().Count() != baselines.Length)
        {
            throw new ArgumentException("Aggregation requires distinct specialists with the same cutoff, horizon and temporal policy, and their explicit scope union.");
        }
        foreach (var baseline in baselines)
        {
            var current = results.SingleOrDefault(result => result.Agent == baseline.Agent);
            if (current is null || baseline.Context.AsOfUtc >= context.AsOfUtc
                || baseline.PayloadSchema != current.PayloadSchema || baseline.Context.AlgorithmVersion != current.Context.AlgorithmVersion
                || baseline.Context.ConfigurationHash != current.Context.ConfigurationHash
                || !SameWindow(current.Context with
                {
                    AsOfUtc = baseline.Context.AsOfUtc
                }, baseline.Context)
                || !current.Context.Scope.SequenceEqual(baseline.Context.Scope))
            {
                throw new ArgumentException("Baseline must precede its matching specialist and preserve its scope, horizon and analytical policy.");
            }
        }
        if (baselines.GroupBy(result => result.Agent).Any(group => group.Count() > 2 || group.Select(result => result.Context.AsOfUtc).Distinct().Count() != group.Count()))
        {
            throw new ArgumentException("At most two distinct baseline cutoffs are supported per specialist.");
        }
        var scores = new List<ParameterScore>();
        foreach (var rule in options.Parameters)
        {
            var current = results.SingleOrDefault(result => result.Agent == rule.Agent);
            var history = baselines.Where(result => result.Agent == rule.Agent).OrderByDescending(result => result.Context.AsOfUtc).ToArray();
            var prior = history.FirstOrDefault();
            var previous = history.Skip(1).FirstOrDefault();
            var equalSpacing = prior is not null && previous is not null
                && context.AsOfUtc - prior.Context.AsOfUtc == prior.Context.AsOfUtc - previous.Context.AsOfUtc;
            var score = ParameterScorer.Calculate(rule, Metric(current, rule.Metric, rule.Unit),
                Metric(prior, rule.Metric, rule.Unit), equalSpacing ? Metric(previous, rule.Metric, rule.Unit) : null,
                rule.ProbabilityMetric is null ? null : Metric(current, rule.ProbabilityMetric, "probability[0,1]"));
            scores.Add(score with
            {
                ResultIds = new[] { current, prior, equalSpacing ? previous : null }.Where(result => result is not null).Select(result => result!.Id).ToArray(),
                Reasons = score.Reasons.Concat(current?.Reasons ?? ["agent-result-missing"])
                    .Concat(previous is not null && !equalSpacing ? ["unequal-baseline-spacing:trend-unavailable"] : Array.Empty<string>()).Distinct().ToArray()
            });
        }
        var domains = new List<DomainScore>();
        foreach (var agent in new[] { "Macro", "Equity", "News", "Risk" })
        {
            var rules = options.Parameters.Where(rule => rule.Agent == agent).ToArray();
            var selected = scores.Where(score => score.Agent == agent).ToArray();
            var weight = rules.Sum(rule => rule.Weight);
            var observed = selected.Zip(rules).Sum(pair => (pair.First.Score ?? 0) * pair.Second.Weight);
            var covered = selected.Zip(rules).Where(pair => pair.First.Score.HasValue).Sum(pair => pair.Second.Weight);
            var coverage = weight == 0 ? 0 : covered / weight;
            var contribution = weight == 0 ? 0 : observed / weight;
            double? fullScore = coverage == 1 ? contribution : null;
            double? pressure = coverage == 1 ? selected.Zip(rules).Sum(pair => pair.First.SignedPressure!.Value * pair.Second.Weight) / weight : null;
            var parent = results.SingleOrDefault(result => result.Agent == agent);
            domains.Add(new(agent, fullScore, contribution, coverage, pressure, parent?.Status ?? "unavailable",
                selected.SelectMany(score => score.Reasons).Distinct().ToArray()));
        }
        var conflicts = domains.Any(domain => domain.SignedPressure >= 25) && domains.Any(domain => domain.SignedPressure <= -25)
            ? new[] { "opposed-domain-pressures:do-not-net-away" } : Array.Empty<string>();
        var risk = scores.Where(score => score.Agent == "Risk" && score.Score.HasValue).Select(score => score.Score).DefaultIfEmpty().Max();
        var scenarios = new List<string>();
        if (risk >= options.RiskGuardrailThreshold)
        {
            scenarios.Add("risk-intensity-guardrail");
        }
        if (domains.Any(domain => domain.Agent == "Macro" && domain.Score >= 75)
            && domains.Any(domain => domain.Agent == "News" && domain.Score >= 75))
        {
            scenarios.Add("joint-macro-news-shock:qualitative-only");
        }
        var coverageTotal = domains.Average(domain => domain.Coverage);
        var observedTotal = domains.Average(domain => domain.ObservedContribution);
        var missing = domains.Where(domain => domain.Coverage == 0).Select(domain => domain.Agent).ToArray();
        return new(results.Select(result => result.Id).ToArray(), conflicts, missing, "Deterministic research intensity; not a return forecast or trade instruction.")
        {
            ScoringPolicy = options with
            {
                Parameters = options.Parameters.ToArray()
            },
            Parameters = scores.ToArray(),
            Domains = domains.ToArray(),
            Coverage = coverageTotal,
            ObservedStressContribution = observedTotal,
            StressScore = coverageTotal == 1 ? Math.Max(observedTotal, risk ?? 0) : null,
            RiskGuardrail = risk,
            Scenarios = scenarios.ToArray(),
            Warnings = ["uncalibrated-policy-scales:not-probabilities", "no-portfolio-exposure-or-causal-asset-mapping", "partial-contributions-are-not-complete-scores"]
        };
    }

    private static bool SameWindow(AnalysisContext left, AnalysisContext right) => left.AsOfUtc == right.AsOfUtc
        && left.Horizon == right.Horizon && left.HorizonUnit == right.HorizonUnit
        && left.TemporalMode == right.TemporalMode && left.TemporalPolicyVersion == right.TemporalPolicyVersion;

    private static double? Metric(AgentResultEnvelope? result, string name, string unit)
    {
        if (result is null || result.Status is "failed" or "unavailable")
        {
            return null;
        }
        using var document = JsonDocument.Parse(result.PayloadJson);
        var root = document.RootElement;
        if (result.Agent == "News" && name == "sentiment")
        {
            if (unit != "lexical-or-model-score[-1,1]" || !root.TryGetProperty("Findings", out var findings) || findings.ValueKind != JsonValueKind.Array)
            {
                throw new ArgumentException("News sentiment requires the supported finding/unit profile.");
            }
            // One content source is one vote; repeated passages cannot amplify its influence.
            var values = findings.EnumerateArray().Select(finding => (Document: finding.GetProperty("DocumentVersionId").GetString(), Value: finding.GetProperty("Sentiment").GetDouble())).ToArray();
            if (values.Any(value => !double.IsFinite(value.Value) || value.Value is < -1 or > 1 || string.IsNullOrWhiteSpace(value.Document)))
            {
                throw new ArgumentException("Invalid retained news sentiment.");
            }
            return values.Length == 0 ? null : values.GroupBy(value => value.Document).Average(group => group.Average(value => value.Value));
        }
        if (!root.TryGetProperty("Metrics", out var metrics) || metrics.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        var selected = metrics.EnumerateArray().Where(metric => metric.GetProperty("Name").GetString() == name
            || (result.Agent == "Risk" && name == "annualized-volatility" && metric.GetProperty("Name").GetString()!.EndsWith(".annualized-volatility", StringComparison.Ordinal))).ToArray();
        if (selected.Any(metric => metric.GetProperty("Unit").GetString() != unit)
            || selected.Any(metric => !metric.TryGetProperty("Method", out var method) || string.IsNullOrWhiteSpace(method.GetString()))
            || (result.Agent != "Risk" && selected.Length > 1))
        {
            throw new ArgumentException("Ambiguous metric or incompatible scoring unit.");
        }
        var valuesSelected = selected.Where(metric => metric.GetProperty("Value").ValueKind != JsonValueKind.Null)
            .Select(metric => metric.GetProperty("Value").GetDouble()).ToArray();
        if (valuesSelected.Any(value => !double.IsFinite(value)))
        {
            throw new ArgumentException("Nonfinite specialist metric.");
        }
        return valuesSelected.Length == 0 ? null : valuesSelected.Max();
    }
}
