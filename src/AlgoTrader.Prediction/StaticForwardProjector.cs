namespace AlgoTrader.Prediction;

public static class StaticForwardProjector
{
    public static StaticForwardProjection Project(StaticForwardModel model, StaticForwardRequest request)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(request);
        StaticForwardTableFitter.ValidateFeatures(request.StateScore, request.MomentumScore, request.MomentumChangeScore, request.LogHalfWidth);
        if (request.ProtocolFingerprint != model.Options.ProtocolFingerprint || string.IsNullOrWhiteSpace(request.AssetId) || !StaticForwardTableFitter.ValidRegime(request.Regime)
            || request.AsOf <= model.TrainingAsOf || request.AsOf <= model.TrainingKnowledgeThrough)
        {
            throw new ArgumentException("Projection requires a valid asset/regime and an artifact trained strictly before the decision.");
        }
        var options = model.Options;
        var global = Distribution(model.Global);
        model.Assets.TryGetValue(request.AssetId, out var asset);
        var assetSupport = asset?.Count ?? 0;
        var prior = assetSupport >= options.MinimumAssetSupport
            ? Blend(asset!, global, options.AssetPriorStrength) : global;
        var value = StaticForwardTableFitter.FeatureValue(request.StateScore, request.MomentumScore, request.MomentumChangeScore, options.Feature);
        var cell = value.HasValue ? model.Cells.SingleOrDefault(cell => cell.AssetId == request.AssetId
            && cell.Bin == StaticForwardTableFitter.Bin(value.Value)
            && cell.Regime == (options.Feature == "StateScoreAndRegime" ? request.Regime : "Any")) : null;
        var support = cell?.Moments.Count ?? 0;
        var reasons = new List<string>();
        if (!request.CoreFactorsAvailable || !request.StateScore.HasValue || !request.MomentumScore.HasValue)
        {
            reasons.Add("MissingCoreFactors");
        }
        if (model.Global.Count < options.MinimumGlobalSupport)
        {
            reasons.Add("LowGlobalSupport");
        }
        if (assetSupport < options.MinimumAssetSupport)
        {
            reasons.Add("LowAssetSupport");
        }
        if (options.Feature != "AssetFrequency" && (!value.HasValue || support < options.MinimumCellSupport))
        {
            reasons.Add(value.HasValue ? "LowCellSupport" : "MissingConditionalFeature");
        }
        var useCell = options.Feature != "AssetFrequency" && cell is not null && support >= options.MinimumCellSupport
            && request.CoreFactorsAvailable;
        var projected = useCell ? Blend(cell!.Moments, prior, options.BinPriorStrength) : prior;
        var probabilities = projected.Take(3).ToArray();
        var priorProbabilities = prior.Take(3).ToArray();
        if (probabilities.Any(value => !double.IsFinite(value) || value is < 0 or > 1)
            || Math.Abs(probabilities.Sum() - 1) > 1e-10)
        {
            throw new ArgumentException("Conditional probabilities must form a finite three-class simplex.");
        }
        var mean = projected[3];
        var dispersion = Math.Sqrt(Math.Max(0, projected[4] - mean * mean));
        var expected = mean * request.LogHalfWidth;
        var lower = (mean - dispersion) * request.LogHalfWidth;
        var upper = (mean + dispersion) * request.LogHalfWidth;
        if (new[] { expected, dispersion, lower, upper }.Any(value => !double.IsFinite(value)))
        {
            throw new ArgumentException("Projected moments must remain finite.");
        }
        var expectedClass = StaticForwardTableFitter.Classify(expected, request.LogHalfWidth);
        // Ties resolve in the declared class order [Down, Stable, Up], just like the retained classifier.
        var modalClass = Array.IndexOf(probabilities, probabilities.Max());
        var lowSupportRisk = Math.Max(1 - Math.Min(1.0, (double)assetSupport / options.MinimumAssetSupport),
            options.Feature == "AssetFrequency" ? 0 : 1 - Math.Min(1.0, (double)support / options.MinimumCellSupport));
        lowSupportRisk = Math.Max(lowSupportRisk, 1 - Math.Min(1.0, (double)model.Global.Count / options.MinimumGlobalSupport));
        return new(request.AssetId, request.AsOf, model.Id, options.TargetId, options.HorizonSessions, options.ProtocolFingerprint,
            request.StateScore, mean, expected, -request.LogHalfWidth, request.LogHalfWidth, dispersion, lower, upper,
            Array.AsReadOnly(probabilities), Array.AsReadOnly(priorProbabilities), probabilities[2] - probabilities[0],
            expectedClass, modalClass, reasons.Count == 0 ? modalClass : null, reasons.Count == 0 ? "EligibleForEvaluation" : "Abstain",
            useCell ? options.Feature : "AssetFrequency", support, assetSupport, model.Global.Count, lowSupportRisk,
            model.ValidationEvidence is null ? "NotEvaluated" : "RetrospectiveInnerValidation", model.ValidationEvidence,
            reasons.AsReadOnly());
    }

    private static double[] Distribution(StaticForwardMoments moments) =>
        [.. moments.ClassCounts.Select(value => (double)value / moments.Count),
            moments.SumNormalizedReturn / moments.Count, moments.SumSquaredNormalizedReturn / moments.Count];

    private static double[] Blend(StaticForwardMoments moments, double[] parent, double strength)
    {
        var local = Distribution(moments);
        var weight = moments.Count / (moments.Count + strength);
        return local.Zip(parent, (value, prior) => weight * value + (1 - weight) * prior).ToArray();
    }
}
