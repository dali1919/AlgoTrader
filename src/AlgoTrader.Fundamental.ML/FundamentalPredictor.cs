using AlgoTrader.Fundamental.Features;
using AlgoTrader.MachineLearning;
using Microsoft.ML;
using Microsoft.ML.Data;

namespace AlgoTrader.Fundamental.ML;

public sealed class FundamentalPredictor : IFundamentalPredictor
{
    public FundamentalPrediction Predict(FundamentalModelArtifact model, FundamentalFeatureSnapshot features)
        => PredictMany(model, [features]).Single();

    public FundamentalPrediction[] PredictMany(FundamentalModelArtifact model, FundamentalFeatureSnapshot[] features)
        => Score(model, features, false);

    public double[][] PredictRawValidation(FundamentalModelArtifact model, FundamentalFeatureSnapshot[] features)
        => Score(model, features, true).Select(prediction => prediction.RawProbabilities).ToArray();

    private static FundamentalPrediction[] Score(FundamentalModelArtifact model, FundamentalFeatureSnapshot[] features, bool rawValidation)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(features);
        model.Options.Validate();
        if (model.Id != FundamentalModelArtifact.ComputeId(model)
            || model.TrainingKnowledgeThrough >= model.CalibrationKnowledgeThrough
            || !double.IsFinite(model.InverseTemperature) || model.InverseTemperature is < 0.05 or > 5)
        {
            throw new ArgumentException("An intact, chronologically calibrated model is required.");
        }
        foreach (var row in features)
        {
            row.Validate();
            if (row.DecisionAt <= (rawValidation ? model.TrainingKnowledgeThrough : model.CalibrationKnowledgeThrough) || row.Profile != model.Profile
                || row.KnowledgeMode != model.KnowledgeMode || !row.FeatureNames.SequenceEqual(model.FeatureNames)
                || row.Values.Count(value => value.HasValue) < row.Values.Length * model.Options.MinimumCoverage)
            {
                throw new ArgumentException("Inference requires fresh compatible out-of-sample features.");
            }
        }
        var context = new MLContext(model.Options.Seed);
        using var stream = new MemoryStream(model.Pipeline, false);
        var pipeline = context.Model.Load(stream, out _);
        var definition = SchemaDefinition.Create(typeof(FundamentalMlInput));
        definition[nameof(FundamentalMlInput.Features)].ColumnType = new VectorDataViewType(NumberDataViewType.Single, model.FeatureNames.Length * 3);
        var data = context.Data.LoadFromEnumerable(features.Select(row => new FundamentalMlInput
        {
            Features = model.Preprocessor.Transform(row)
        }), definition);
        var scores = context.Data.CreateEnumerable<FundamentalMlOutput>(pipeline.Transform(data), false).Select(row => row.Score).ToArray();
        return scores.Select((score, index) =>
        {
            if (score.Length != model.Options.ClassOrder.Length)
            {
                throw new InvalidDataException("Native class schema does not match the model.");
            }
            var raw = FundamentalCalibration.Apply(score, 1, model.Options.ProbabilityFloor);
            var calibrated = FundamentalCalibration.Apply(score, model.InverseTemperature, model.Options.ProbabilityFloor);
            var signal = new MulticlassEngineSignal("Fundamental", model.Id, features[index].Symbol, model.Options.TargetId,
                model.Options.HorizonSessions, model.Options.Currency, model.Options.ClassOrder.ToArray(), features[index].DecisionAt,
                rawValidation ? model.TrainingKnowledgeThrough : model.CalibrationKnowledgeThrough, rawValidation ? raw : calibrated);
            signal.Validate();
            return new FundamentalPrediction(signal, raw);
        }).ToArray();
    }
}
