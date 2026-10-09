using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

// All features MUST be known by AsOf; labels are only available after OutcomeKnownAt.
public sealed record EventFeatureRow(string EventId, DateTimeOffset AsOf, DateTimeOffset OutcomeKnownAt,
    string EventCategory, double[] Features, bool EventOccurred, double? ForwardAbnormalReturn,
    string? EvidenceUrl = null);
public sealed record TrainingOptions(int Epochs = 350, double LearningRate = 0.04,
    double L2 = 0.01, int MinimumSamples = 30, int EmbargoDays = 7, double ValidationFraction = 0.2);
public sealed record ModelArtifact(string Id, string Category, DateTimeOffset TrainedAt, DateTimeOffset TrainingCutoff,
    int FeatureCount, double[] FeatureMeans, double[] FeatureScales, double[] Coefficients,
    int TrainSamples, int ValidationSamples, double ValidationBrier, double ValidationBaselineBrier,
    double ValidationLogLoss, double ImpactMean, double ImpactStdDev, int PositiveImpactSamples,
    string TrainingDataHash, string Status);
public sealed record EventProbabilityForecast(string ModelId, string Category, DateTimeOffset AsOf,
    double Probability, double? ExpectedAbnormalReturnIfEvent, double? ScenarioExpectedAbnormalReturn,
    double? ImpactStdDev, string Status, string[] Warnings);
public sealed record CalibrationBin(double Lower, double Upper, int Count, double MeanPredicted, double ObservedFrequency);
public sealed record ValidationReport(double Brier, double BaselineBrier, double LogLoss, CalibrationBin[] Bins);

public static class EventProbabilityTrainer
{
    public static ModelArtifact Train(string category, IEnumerable<EventFeatureRow> observations,
        DateTimeOffset cutoff, TrainingOptions? options = null)
    {
        var opt = options ?? new TrainingOptions();
        if (opt.Epochs is < 1 or > 10000 || opt.LearningRate is <= 0 or > 1 || !double.IsFinite(opt.LearningRate) || !double.IsFinite(opt.L2) || opt.L2 < 0 || !double.IsFinite(opt.ValidationFraction) ||
            opt.ValidationFraction is <= 0 or >= 0.5 || opt.EmbargoDays < 0 || opt.MinimumSamples < 10)
            throw new ArgumentOutOfRangeException(nameof(options));
        var rows = observations.Where(x => x.EventCategory == category && x.AsOf <= cutoff &&
            x.OutcomeKnownAt <= cutoff && x.OutcomeKnownAt >= x.AsOf)
            .OrderBy(x => x.AsOf).ThenBy(x => x.EventId, StringComparer.Ordinal).ToArray();
        if (rows.Length < opt.MinimumSamples) throw new InvalidOperationException("Insufficient matured training samples");
        if (rows.Select(x => x.EventId).Distinct(StringComparer.Ordinal).Count() != rows.Length)
            throw new InvalidOperationException("Duplicate event identifiers");
        int n = rows[0].Features.Length;
        if (n is < 1 or > 128 || rows.Any(x => x.Features.Length != n || x.Features.Any(v => !double.IsFinite(v)) ||
            (x.ForwardAbnormalReturn is double r && !double.IsFinite(r))))
            throw new ArgumentException("Invalid feature schema or nonfinite value");
        // A temporal embargo prevents outcomes from the training period leaking into validation.
        int split = Math.Clamp((int)Math.Floor(rows.Length * (1 - opt.ValidationFraction)), 1, rows.Length - 1);
        var valStart = rows[split].AsOf;
        var train = rows.Take(split).Where(x => x.OutcomeKnownAt < valStart.AddDays(-opt.EmbargoDays)).ToArray();
        var validation = rows.Skip(split).ToArray();
        if (train.Length < 10 || validation.Length < 5) throw new InvalidOperationException("Insufficient train/validation rows after embargo");
        var means = new double[n]; var scales = new double[n];
        for (int j = 0; j < n; j++)
        {
            means[j] = train.Average(x => x.Features[j]);
            scales[j] = Math.Sqrt(train.Average(x => Math.Pow(x.Features[j] - means[j], 2)));
            if (scales[j] < 1e-10) scales[j] = 1;
        }
        var weights = new double[n + 1];
        var prevalence = Math.Clamp(train.Average(x => x.EventOccurred ? 1.0 : 0.0), 1e-5, 1 - 1e-5);
        weights[0] = Math.Log(prevalence / (1 - prevalence));
        for (int epoch = 0; epoch < opt.Epochs; epoch++)
        {
            var gradient = new double[n + 1];
            foreach (var row in train)
            {
                var p = Predict(weights, means, scales, row.Features);
                var delta = p - (row.EventOccurred ? 1 : 0);
                gradient[0] += delta;
                for (int j = 0; j < n; j++) gradient[j + 1] += delta * ((row.Features[j] - means[j]) / scales[j]);
            }
            weights[0] -= opt.LearningRate * gradient[0] / train.Length;
            for (int j = 1; j <= n; j++)
                weights[j] -= opt.LearningRate * (gradient[j] / train.Length + opt.L2 * weights[j]);
        }
        var probabilities = validation.Select(x => Predict(weights, means, scales, x.Features)).ToArray();
        var stats = Evaluate(validation.Select(x => x.EventOccurred).ToArray(), probabilities, prevalence);
        var impacts = train.Where(x => x.EventOccurred && x.ForwardAbnormalReturn.HasValue)
            .Select(x => x.ForwardAbnormalReturn!.Value).ToArray();
        var impactMean = impacts.Length > 0 ? impacts.Average() : 0;
        var impactSd = impacts.Length > 1 ? Math.Sqrt(impacts.Sum(x => Math.Pow(x - impactMean, 2)) / (impacts.Length - 1)) : 0;
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", rows.Select(x =>
            $"{x.EventId}|{x.AsOf:O}|{x.OutcomeKnownAt:O}|{string.Join(',', x.Features.Select(v => v.ToString("R", CultureInfo.InvariantCulture)))}|{x.EventOccurred}|{x.ForwardAbnormalReturn?.ToString("R", CultureInfo.InvariantCulture)}")))));
        var status = stats.Brier < stats.BaselineBrier && impacts.Length >= 10 ? "experimental" : "insufficient-evidence";
        return new ModelArtifact(Guid.NewGuid().ToString("N"), category, DateTimeOffset.UtcNow, cutoff, n,
            means, scales, weights, train.Length, validation.Length, stats.Brier, stats.BaselineBrier,
            stats.LogLoss, impactMean, impactSd, impacts.Length, digest, status);
    }

    public static EventProbabilityForecast Forecast(ModelArtifact model, DateTimeOffset asOf, double[] features)
    {
        if (features.Length != model.FeatureCount || features.Any(v => !double.IsFinite(v)))
            throw new ArgumentException("Feature schema mismatch");
        if (asOf < model.TrainingCutoff) throw new InvalidOperationException("Cannot use future-trained model for historical inference");
        var p = Predict(model.Coefficients, model.FeatureMeans, model.FeatureScales, features);
        var warnings = new List<string> { "Forecast is experimental; not a trading instruction" };
        if (model.Status != "experimental") warnings.Add("Validation did not beat prevalence baseline or impact sample is insufficient");
        if (model.PositiveImpactSamples < 30) warnings.Add("Conditional impact estimate has a small sample");
        var available = model.PositiveImpactSamples >= 10;
        return new(model.Id, model.Category, asOf, p, available ? model.ImpactMean : null,
            available ? p * model.ImpactMean : null, available ? model.ImpactStdDev : null,
            model.Status, warnings.ToArray());
    }
    public static ValidationReport Evaluate(bool[] outcomes, double[] probabilities, double baseline)
    {
        if (outcomes.Length != probabilities.Length || outcomes.Length == 0 ||
            !double.IsFinite(baseline) || baseline is < 0 or > 1 ||
            probabilities.Any(p => !double.IsFinite(p) || p < 0 || p > 1)) throw new ArgumentException("Invalid validation inputs");
        var brier = outcomes.Select((y, i) => Math.Pow(probabilities[i] - (y ? 1 : 0), 2)).Average();
        var baseBrier = outcomes.Average(y => Math.Pow(baseline - (y ? 1 : 0), 2));
        var logLoss = outcomes.Select((y, i) => { var p = Math.Clamp(probabilities[i], 1e-12, 1 - 1e-12); return -(y ? Math.Log(p) : Math.Log(1 - p)); }).Average();
        var bins = Enumerable.Range(0, 10).Select(k =>
        {
            var indexes = Enumerable.Range(0, outcomes.Length).Where(i => Math.Min(9, (int)(probabilities[i] * 10)) == k).ToArray();
            return new CalibrationBin(k / 10.0, (k + 1) / 10.0, indexes.Length,
                indexes.Length == 0 ? 0 : indexes.Average(i => probabilities[i]),
                indexes.Length == 0 ? 0 : indexes.Average(i => outcomes[i] ? 1.0 : 0));
        }).ToArray();
        return new(brier, baseBrier, logLoss, bins);
    }
    private static double Predict(double[] w, double[] means, double[] scales, double[] x)
    {
        double z = w[0];
        for (int j = 0; j < x.Length; j++) z += w[j + 1] * ((x[j] - means[j]) / scales[j]);
        return z >= 0 ? 1 / (1 + Math.Exp(-z)) : Math.Exp(z) / (1 + Math.Exp(z));
    }
}

public sealed record EvidenceObservation(string DocumentId, string Url, string Quote, string Topic,
    string Direction, DateTimeOffset FirstSeenAt, bool PrimarySource, string ContentHash);
public sealed record EvidenceAssessment(string Topic, int IndependentSources, bool HasPrimarySource,
    bool Verified, string[] EvidenceIds, string[] Warnings);
public static class EvidenceVerifier
{
    public static EvidenceAssessment Assess(string topic, IEnumerable<EvidenceObservation> observations,
        IReadOnlyDictionary<string, string> sourceDocuments, DateTimeOffset asOf, int minIndependentSources = 2)
    {
        if (minIndependentSources < 2) throw new ArgumentOutOfRangeException(nameof(minIndependentSources));
        var candidates = observations.Where(o => o.Topic == topic && o.FirstSeenAt <= asOf).ToArray();
        var valid = candidates.Where(o => Uri.TryCreate(o.Url, UriKind.Absolute, out var u) && u.Scheme == "https" &&
            !string.IsNullOrWhiteSpace(o.Quote) && sourceDocuments.TryGetValue(o.DocumentId, out var content) &&
            content.Contains(o.Quote, StringComparison.Ordinal)).ToArray();
        // Independence is approximated by registrable domain; this is a conservative heuristic, not proof.
        static string Domain(string url) { var parts = new Uri(url).DnsSafeHost.Split('.'); return parts.Length < 2 ? new Uri(url).DnsSafeHost : string.Join('.', parts.TakeLast(2)); }
        var sources = valid.Select(x => Domain(x.Url)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var hasPrimary = valid.Any(x => x.PrimarySource);
        var directions = valid.Select(x => x.Direction.Trim().ToLowerInvariant()).Where(x => x.Length > 0).Distinct().ToArray();
        var warnings = new List<string>();
        if (sources < minIndependentSources) warnings.Add("Insufficient independent domains");
        if (!hasPrimary) warnings.Add("No primary source");
        if (directions.Length > 1) warnings.Add("Contradictory directions; manual review required");
        if (valid.Length != candidates.Length) warnings.Add("Some evidence quotes could not be verified");
        return new(topic, sources, hasPrimary, warnings.Count == 0,
            valid.Select(x => x.DocumentId).Distinct().ToArray(), warnings.ToArray());
    }
}
