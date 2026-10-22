using Microsoft.ML;

namespace AlgoTrader.Technical.ML;

public sealed class TechnicalTrendPredictor : ITechnicalTrendPredictor
{
    public double[][] PredictMany(TechnicalTrendModel model, TechnicalMlRow[] rows)
        => PredictVariants(model, rows).Select(result => result.Selected).ToArray();

    public TechnicalTrendPredictionVariants[] PredictVariants(TechnicalTrendModel model, TechnicalMlRow[] rows)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(model.Protocol);
        model.Protocol.Validate();
        bool ValidDistribution(double[]? values) => values is not null && values.Length == model.Protocol.ClassNames.Count
            && values.All(value => double.IsFinite(value) && value is >= 0 and <= 1) && Math.Abs(values.Sum() - 1) < 1e-9;
        if (model.Pipeline is null || model.FeatureNames is null || !Enum.IsDefined(model.Algorithm)
            || !ValidDistribution(model.TrainingFrequencies) || model.AssetTrainingFrequencies is null
            || model.AssetTrainingFrequencies.Any(pair => string.IsNullOrWhiteSpace(pair.Key) || !ValidDistribution(pair.Value))
            || model.TrainingRows < model.Protocol.MinimumClassSupport * model.Protocol.ClassNames.Count
            || model.CalibrationRows < (model.Protocol.Support?.MinimumCalibrationRows ?? model.Protocol.MinimumClassSupport * model.Protocol.ClassNames.Count)
            || model.Id != TechnicalTrendModel.ComputeId(model)
            || !model.FeatureNames.SequenceEqual(TechnicalMlDataset.FeatureNames)
            || model.TrainingKnowledgeThrough >= model.CalibrationKnowledgeThrough
            || !double.IsFinite(model.CalibrationInverseTemperature)
            || (model.Protocol.Selection?.Enabled == true) != (model.Selection is not null)
            || model.Selection is not null && (model.Selection.Mode is not ("Raw" or "Calibrated" or "Reference")
                || model.Selection.InverseTemperature != model.CalibrationInverseTemperature
                || model.Selection.Mode != "Calibrated" && model.CalibrationInverseTemperature != 1)
            || model.Protocol.CalibrationOptions.Enabled && (model.CalibrationInverseTemperature < model.Protocol.CalibrationOptions.MinimumInverseTemperature
                || model.CalibrationInverseTemperature > model.Protocol.CalibrationOptions.MaximumInverseTemperature)
            || !model.Protocol.CalibrationOptions.Enabled && model.CalibrationInverseTemperature != 1
            || rows.Any(row => row is null || row.AsOf <= model.CalibrationKnowledgeThrough || row.Features is null
                || row.Features.Length != TechnicalMlDataset.FeatureCount || row.Features.Any(value => !float.IsFinite(value))))
        {
            throw new ArgumentException("Intact multiclass artifacts and strictly out-of-sample finite inference rows are required.");
        }
        float[][] predictions;
        if (model.Protocol.TrainingOptions.Stability is not null)
        {
            if (model.Algorithm != TechnicalMlAlgorithm.LogisticRegression)
            {
                throw new InvalidDataException("Controlled artifacts require logistic softmax.");
            }
            var controlled = System.Text.Json.JsonSerializer.Deserialize<ControlledSoftmaxModel>(model.Pipeline)
                ?? throw new InvalidDataException("Missing controlled model.");
            predictions = rows.Select(row => controlled.Predict(model.Protocol.SelectFeatures(row.Features)).Select(value => (float)value).ToArray()).ToArray();
        }
        else
        {
            predictions = PredictLegacy(model, rows);
        }
        return rows.Select((row, index) => Variants(model, row, predictions[index])).ToArray();
    }

    private static float[][] PredictLegacy(TechnicalTrendModel model, TechnicalMlRow[] rows)
    {
        var context = new MLContext(seed: model.Protocol.Seed);
        using var stream = new MemoryStream(model.Pipeline, false);
        var pipeline = context.Model.Load(stream, out _);
        using var engine = context.Model.CreatePredictionEngine<TechnicalTrendInput, TechnicalTrendOutput>(pipeline);
        return rows.Select(row => engine.Predict(new TechnicalTrendInput { Features = model.Protocol.SelectFeatures(row.Features) }).Score).ToArray();
    }

    private static TechnicalTrendPredictionVariants Variants(TechnicalTrendModel model, TechnicalMlRow row, float[] scores)
    {
        if (scores.Length != model.Protocol.ClassNames.Count)
        {
            throw new InvalidDataException("Native class count does not match the target contract.");
        }
        var raw = TechnicalTrendCalibration.Apply(scores, 1, model.Protocol.CalibrationOptions.ProbabilityFloor);
        // Preserve the fitted candidate for ablation even when raw/reference won the validation gate.
        var calibratedTemperature = model.Selection?.Candidates.FirstOrDefault(candidate => candidate.Mode == "Calibrated")?.InverseTemperature
            ?? model.CalibrationInverseTemperature;
        var calibrated = TechnicalTrendCalibration.Apply(scores, calibratedTemperature, model.Protocol.CalibrationOptions.ProbabilityFloor);
        var mode = model.Selection?.Mode ?? (model.Protocol.CalibrationOptions.Enabled ? "Calibrated" : "Raw");
        var selected = mode switch
        {
            "Reference" => (model.AssetTrainingFrequencies.GetValueOrDefault(row.Symbol) ?? model.TrainingFrequencies).ToArray(),
            "Raw" => raw,
            _ => calibrated
        };
        return new TechnicalTrendPredictionVariants(raw, calibrated, selected, mode);
    }
}


