using Microsoft.ML;

namespace AlgoTrader.Technical.ML;

public sealed class TechnicalMlPredictor : ITechnicalMlPredictor
{
    public double Predict(TechnicalMlModel model, TechnicalMlRow row) => PredictMany(model, [row])[0];

    public double[] PredictMany(TechnicalMlModel model, TechnicalMlRow[] rows)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(rows);
        if (model.Protocol is null || model.FeatureNames is null || model.Pipeline is null || model.CalibrationDiagnostics is null
            || model.TrainingKnowledgeThrough >= model.CalibrationKnowledgeThrough
            || model.Id != TechnicalMlIntegrity.Compute(model) || !model.CalibrationDiagnostics.Converged
            || !model.FeatureNames.SequenceEqual(TechnicalMlDataset.FeatureNames)
            || model.PriceConvention != "SplitAdjustedOHLCNoDividends"
            || !double.IsFinite(model.CalibrationSlope) || !double.IsFinite(model.CalibrationIntercept)
            || rows.Any(row => row is null || row.AsOf <= model.CalibrationKnowledgeThrough
                || row.Features is null || row.Features.Length != TechnicalMlDataset.FeatureCount
                || row.Features.Any(value => !float.IsFinite(value))))
        {
            throw new ArgumentException("Model integrity, schema and strictly future finite inference rows are required.");
        }
        var context = new MLContext(seed: model.Protocol.Seed);
        using var stream = new MemoryStream(model.Pipeline, writable: false);
        var pipeline = context.Model.Load(stream, out _);
        using var engine = context.Model.CreatePredictionEngine<TechnicalMlInput, TechnicalMlOutput>(pipeline);
        return rows.Select(row =>
        {
            var margin = engine.Predict(new TechnicalMlInput { Features = row.Features }).Score;
            if (!float.IsFinite(margin))
            {
                throw new InvalidOperationException("The model produced a non-finite margin.");
            }
            return Sigmoid(model.CalibrationIntercept + model.CalibrationSlope * margin);
        }).ToArray();
    }

    internal static double Sigmoid(double value)
    {
        if (value >= 0)
        {
            return 1 / (1 + Math.Exp(-value));
        }
        var exponential = Math.Exp(value);
        return exponential / (1 + exponential);
    }
}
