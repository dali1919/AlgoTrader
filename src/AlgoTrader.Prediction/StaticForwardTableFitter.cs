using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

public static class StaticForwardTableFitter
{
    public static StaticForwardModel Fit(IReadOnlyList<StaticForwardObservation> observations,
        IReadOnlyDictionary<string, DateTimeOffset> knowledgeLimits, DateTimeOffset trainingAsOf,
        StaticForwardOptions options, StaticForwardValidationEvidence? validationEvidence = null)
    {
        ArgumentNullException.ThrowIfNull(observations);
        ArgumentNullException.ThrowIfNull(knowledgeLimits);
        ValidateOptions(options);
        ValidateEvidence(validationEvidence, trainingAsOf);
        if (knowledgeLimits.Count == 0 || knowledgeLimits.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || pair.Value >= trainingAsOf)
            || observations.Select(row => (row.AssetId, row.AsOf)).Distinct().Count() != observations.Count)
        {
            throw new ArgumentException("Explicit past knowledge limits and unique asset/decision observations are required.");
        }
        var mature = new List<StaticForwardObservation>();
        var unlabelled = 0;
        foreach (var row in observations)
        {
            ValidateFeatures(row.StateScore, row.MomentumScore, row.MomentumChangeScore, row.LogHalfWidth);
            if (string.IsNullOrWhiteSpace(row.AssetId) || !knowledgeLimits.TryGetValue(row.AssetId, out var limit)
                || !ValidRegime(row.Regime))
            {
                throw new ArgumentException("Every observation needs a declared asset knowledge limit and regime.");
            }
            if (row.Outcome is null && row.OutcomeKnownAt is null && row.ForwardLogReturn is null)
            {
                unlabelled++;
                continue;
            }
            if (row.Outcome is null || row.OutcomeKnownAt is null || row.ForwardLogReturn is null
                || !double.IsFinite(row.ForwardLogReturn.Value) || row.Outcome is < 0 or > 2
                || row.AsOf >= limit || row.OutcomeKnownAt >= limit || row.OutcomeKnownAt <= row.AsOf
                || row.Outcome != Classify(row.ForwardLogReturn.Value, row.LogHalfWidth))
            {
                throw new ArgumentException("Training requires complete target-consistent outcomes strictly mature before each knowledge limit.");
            }
            mature.Add(row);
        }
        if (mature.Count == 0)
        {
            throw new ArgumentException("At least one mature outcome is required.");
        }
        var ordered = mature.OrderBy(row => row.AssetId, StringComparer.Ordinal).ThenBy(row => row.AsOf).ToArray();
        var global = Moments(ordered);
        var assets = ordered.GroupBy(row => row.AssetId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => Moments(group), StringComparer.Ordinal);
        var cells = options.Feature == "AssetFrequency" ? [] : ordered
            .Where(row => row.CoreFactorsAvailable && FeatureValue(row.StateScore, row.MomentumScore, row.MomentumChangeScore, options.Feature).HasValue)
            .GroupBy(row => (row.AssetId,
                Bin: Bin(FeatureValue(row.StateScore, row.MomentumScore, row.MomentumChangeScore, options.Feature)!.Value),
                Regime: options.Feature == "StateScoreAndRegime" ? row.Regime : "Any"))
            .Select(group => new StaticForwardCell(group.Key.AssetId, group.Key.Bin, group.Key.Regime, Moments(group))).ToArray();
        return new("static-forward-table-v1", trainingAsOf, ordered.Max(row => row.OutcomeKnownAt!.Value),
            knowledgeLimits, options, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(ordered)))),
            global, assets, cells, unlabelled, validationEvidence);
    }

    internal static void ValidateOptions(StaticForwardOptions options)
    {
        if (options is null || string.IsNullOrWhiteSpace(options.TargetId) || options.HorizonSessions < 1
            || options.Feature is not ("AssetFrequency" or "StateScore" or "StateScoreAndRegime" or "Momentum" or "MomentumChange")
            || !double.IsFinite(options.BinPriorStrength) || options.BinPriorStrength < 0
            || !double.IsFinite(options.AssetPriorStrength) || options.AssetPriorStrength < 0
            || options.MinimumCellSupport < 1 || options.MinimumAssetSupport < 1 || options.MinimumGlobalSupport < 1
            || options.ProtocolFingerprint is null || options.ProtocolFingerprint.Length != 64 || !options.ProtocolFingerprint.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("An explicit target/configuration fingerprint, supported feature and valid shrinkage/support settings are required.");
        }
    }

    internal static void ValidateEvidence(StaticForwardValidationEvidence? evidence, DateTimeOffset trainingAsOf)
    {
        if (evidence is not null && (evidence.ValidationStart >= evidence.ValidationEnd || evidence.ValidationEnd > trainingAsOf
            || evidence.OutcomeKnowledgeThrough >= trainingAsOf || evidence.OutcomeKnowledgeThrough < evidence.ValidationStart
            || evidence.Rows < 1 || !double.IsFinite(evidence.Brier) || evidence.Brier is < 0 or > 2
            || !double.IsFinite(evidence.BaselineBrier) || evidence.BaselineBrier is < 0 or > 2
            || !double.IsFinite(evidence.LogLoss) || evidence.LogLoss < 0 || !double.IsFinite(evidence.Coverage)
            || evidence.Coverage is < 0 or > 1 || string.IsNullOrWhiteSpace(evidence.SelectionStatus)))
        {
            throw new ArgumentException("Reliability evidence must describe a completed past validation segment and finite metrics.");
        }
    }

    internal static void ValidateFeatures(double? state, double? momentum, double? momentumChange, double logHalfWidth)
    {
        if (!double.IsFinite(logHalfWidth) || logHalfWidth <= 0
            || new[] { state, momentum, momentumChange }.Any(value => value.HasValue && (!double.IsFinite(value.Value) || value is < -1 or > 1)))
        {
            throw new ArgumentException("Finite normalized scores in [-1,1] and a positive frozen target half-width are required.");
        }
    }

    internal static bool ValidRegime(string regime) => regime is "Bull" or "Bear" or "Sideways" or "Transition";

    internal static double? FeatureValue(double? state, double? momentum, double? momentumChange, string feature) => feature switch
    {
        "StateScore" or "StateScoreAndRegime" => state,
        "Momentum" => momentum,
        "MomentumChange" => momentumChange,
        _ => null
    };

    internal static int Bin(double value) => value < -0.6 ? 0 : value < -0.2 ? 1 : value <= 0.2 ? 2 : value <= 0.6 ? 3 : 4;

    internal static int Classify(double value, double halfWidth) => value < -halfWidth ? 0 : value > halfWidth ? 2 : 1;

    private static StaticForwardMoments Moments(IEnumerable<StaticForwardObservation> rows)
    {
        var counts = new int[3];
        var sum = 0.0;
        var sumSquares = 0.0;
        foreach (var row in rows)
        {
            var normalized = row.ForwardLogReturn!.Value / row.LogHalfWidth;
            counts[row.Outcome!.Value]++;
            sum += normalized;
            sumSquares += normalized * normalized;
        }
        return new(counts.Sum(), counts, sum, sumSquares);
    }
}
