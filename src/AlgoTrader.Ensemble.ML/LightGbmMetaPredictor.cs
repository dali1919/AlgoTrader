using System.Text.Json;
using AlgoTrader.MachineLearning;
using Microsoft.ML;

namespace AlgoTrader.Ensemble.ML;

public sealed class LightGbmMetaPredictor
{
    private readonly LightGbmMetaModel _model;
    private readonly MLContext _context;
    private readonly ITransformer _pipeline;

    public LightGbmMetaPredictor(LightGbmMetaModel model)
    {
        model.Options.Validate();
        if (model.Id != LightGbmMetaModel.ComputeId(model) || model.TrainingKnowledgeThrough >= model.CalibrationStart
            || model.CalibrationStart > model.CalibrationKnowledgeThrough || !double.IsFinite(model.InverseTemperature)
            || model.InverseTemperature is < .05 or > 5 || model.ClassOrder.Length < 2
            || !model.FeatureNames.SequenceEqual(LightGbmMetaFeatures.Names(model.ClassOrder, model.Options)))
        {
            throw new ArgumentException("An intact compatible LightGBM artifact with independent chronological calibration is required.");
        }
        // Freeze public mutable arrays before caching a native pipeline for repeated inference.
        _model = JsonSerializer.Deserialize<LightGbmMetaModel>(JsonSerializer.Serialize(model))!;
        _context = new MLContext(model.Options.PartitionOptions.Seed);
        using var memory = new MemoryStream(_model.Pipeline, false);
        _pipeline = _context.Model.Load(memory, out _);
    }

    public LearnedEnsemblePrediction Predict(MlFeatureSnapshot snapshot)
    {
        var fallback = ValidateSnapshot(snapshot);
        if (fallback is not null)
        {
            return fallback;
        }
        var scores = _context.Data.CreateEnumerable<LearnedEnsembleOutput>(_pipeline.Transform(LightGbmMetaNative.Data(_context,
            [new LightGbmMetaNativeInput { Features = LightGbmMetaFeatures.ApplyExpertMask(snapshot.Values, _model.FeatureNames, _model.Options) }], snapshot.Values.Length)), false).Single().Score;
        if (scores.Length != _model.ClassOrder.Length)
        {
            throw new InvalidDataException("LightGBM output does not match the frozen ordered classes.");
        }
        return new(LearnedEnsembleCalibration.Apply(scores, _model.InverseTemperature, _model.Options.PartitionOptions.ProbabilityFloor),
            "LightGbmMeta", _model.Id, LearnedEnsembleCalibration.Apply(scores, 1, _model.Options.PartitionOptions.ProbabilityFloor));
    }

    public LearnedEnsemblePrediction[] PredictMany(MlFeatureSnapshot[] snapshots)
    {
        ArgumentNullException.ThrowIfNull(snapshots);
        var fallbacks = snapshots.Select(ValidateSnapshot).ToArray();
        var indices = Enumerable.Range(0, snapshots.Length).Where(index => fallbacks[index] is null).ToArray();
        var results = fallbacks.Select(value => value!).ToArray();
        if (indices.Length == 0)
        {
            return results;
        }
        var inputs = indices.Select(index => new LightGbmMetaNativeInput
        {
            Features = LightGbmMetaFeatures.ApplyExpertMask(snapshots[index].Values, _model.FeatureNames, _model.Options)
        }).ToArray();
        var scores = _context.Data.CreateEnumerable<LearnedEnsembleOutput>(_pipeline.Transform(
            LightGbmMetaNative.Data(_context, inputs, _model.FeatureNames.Length)), false).Select(row => row.Score).ToArray();
        for (var index = 0; index < indices.Length; index++)
        {
            if (scores[index].Length != _model.ClassOrder.Length)
            {
                throw new InvalidDataException("LightGBM output does not match the frozen ordered classes.");
            }
            results[indices[index]] = new(LearnedEnsembleCalibration.Apply(scores[index], _model.InverseTemperature, _model.Options.PartitionOptions.ProbabilityFloor),
                "LightGbmMeta", _model.Id, LearnedEnsembleCalibration.Apply(scores[index], 1, _model.Options.PartitionOptions.ProbabilityFloor));
        }
        return results;
    }

    private LearnedEnsemblePrediction? ValidateSnapshot(MlFeatureSnapshot snapshot)
    {
        snapshot.Validate();
        var classes = LightGbmMetaFeatures.TechnicalClasses(_model.ClassOrder, _model.Options).Length;
        var fundamentalClasses = LightGbmMetaFeatures.FundamentalClasses(_model.ClassOrder, _model.Options).Length;
        var presence = classes + fundamentalClasses;
        if (snapshot.EngineId != LightGbmMetaModel.Engine || snapshot.SchemaId != _model.SchemaId
            || snapshot.AsOf <= _model.CalibrationKnowledgeThrough || snapshot.Values.Length != _model.FeatureNames.Length
            || snapshot.Values.Take(classes).Any(value => value is < 0 or > 1)
            || Math.Abs(snapshot.Values.Take(classes).Sum() - 1) > 1e-6
            || snapshot.Values[presence] is not (0 or 1))
        {
            throw new ArgumentException("An intact compatible snapshot strictly after model knowledge is required.");
        }
        var fundamental = snapshot.Values.Skip(classes).Take(fundamentalClasses).ToArray();
        if (fundamental.Any(value => value is < 0 or > 1)
            || snapshot.Values[presence] == 1 && Math.Abs(fundamental.Sum() - 1) > 1e-6
            || snapshot.Values[presence] == 0 && fundamental.Any(value => value != 0))
        {
            throw new ArgumentException("Fundamental probabilities must match their explicit availability mask.");
        }
        var contextStart = presence + 1;
        if (_model.Options.MacroTarget is not null)
        {
            var macroCount = _model.Options.MacroTarget.ClassOrder.Length;
            var macro = snapshot.Values.Skip(contextStart).Take(macroCount).ToArray();
            var present = snapshot.Values[contextStart + macroCount];
            if (present is not (0 or 1) || macro.Any(value => value is < 0 or > 1)
                || present == 1 && Math.Abs(macro.Sum() - 1) > 1e-6 || present == 0 && macro.Any(value => value != 0))
            {
                throw new ArgumentException("Macro probabilities must preserve their explicit availability mask.");
            }
            if (present == 0)
            {
                throw new InvalidOperationException("The configured macro expert is unavailable; three-expert forecast withheld.");
            }
            contextStart += macroCount + 1;
        }
        for (var index = contextStart; index < contextStart + 2 * _model.Options.ContextFeatures.Length; index += 2)
        {
            if (snapshot.Values[index + 1] is not (0 or 1) || snapshot.Values[index + 1] == 0 && snapshot.Values[index] != 0)
            {
                throw new ArgumentException("Context values must preserve their explicit missingness masks.");
            }
        }
        var categoryIndex = contextStart + 2 * _model.Options.ContextFeatures.Length;
        foreach (var definition in _model.Options.CategoryFeatures)
        {
            var flags = snapshot.Values.Skip(categoryIndex).Take(definition.AllowedValues.Length).ToArray();
            var present = snapshot.Values[categoryIndex + definition.AllowedValues.Length];
            if (present is not (0 or 1) || flags.Any(value => value is not (0 or 1))
                || present == 0 && flags.Any(value => value != 0) || present == 1 && flags.Sum() == 0)
            {
                throw new ArgumentException("Regime flags must preserve their categorical availability masks.");
            }
            categoryIndex += definition.AllowedValues.Length + 1;
        }
        var rawTechnical = snapshot.Values.Take(classes).Select(value => (double)value).ToArray();
        var technical = rawTechnical.Select(value => value / rawTechnical.Sum()).ToArray();
        var asset = snapshot.Values.TakeLast(LightGbmMetaFeatures.AssetClasses.Count).ToArray();
        if (asset.Any(value => value is not (0 or 1)) || asset.Sum() != 1)
        {
            throw new ArgumentException("Asset class must be a declared one-hot category.");
        }
        var assetName = LightGbmMetaFeatures.AssetClasses[Array.IndexOf(asset, 1f)];
        if (snapshot.Values[presence] == 0 || !_model.TrainedAssetClasses.Contains(assetName))
        {
            var sourceTarget = _model.Options.TechnicalTarget;
            if (sourceTarget is not null && (sourceTarget.TargetId != _model.TargetId || sourceTarget.HorizonSessions != _model.HorizonSessions
                || sourceTarget.Currency != _model.Currency || !sourceTarget.ClassOrder.SequenceEqual(_model.ClassOrder)))
            {
                throw new InvalidOperationException("Technical fallback is incompatible with the aggregate output target; forecast withheld.");
            }
            return new(technical, snapshot.Values[presence] == 0 ? "TechnicalOnlyMissingFundamental" : "TechnicalOnlyUnseenAssetClass", _model.Id, technical);
        }
        return null;
    }

}
