using AlgoTrader.MachineLearning;
using Microsoft.ML;
using Microsoft.ML.Data;

namespace AlgoTrader.Ensemble.ML;

public sealed class LearnedEnsemblePredictor
{
    public LearnedEnsemblePrediction Predict(LearnedEnsembleModel model, MulticlassEngineSignal technical,
        MulticlassEngineSignal? fundamental)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(technical);
        model.Options.Validate();
        technical.Validate();
        if (model.Id != LearnedEnsembleModel.ComputeId(model) || model.CalibrationKnowledgeThrough >= technical.DecisionAt
            || model.TrainingKnowledgeThrough >= model.CalibrationStart || model.CalibrationStart > model.CalibrationKnowledgeThrough
            || model.TargetId != technical.TargetId || model.HorizonSessions != technical.HorizonSessions
            || model.Currency != technical.Currency || !model.ClassOrder.SequenceEqual(technical.ClassOrder)
            || !model.FeatureNames.SequenceEqual(LearnedEnsembleFeatures.Names(model.ClassOrder))
            || !double.IsFinite(model.InverseTemperature) || model.InverseTemperature is < 0.05 or > 5)
        {
            throw new ArgumentException("An intact compatible meta-model calibrated strictly before inference is required.");
        }
        if (fundamental is null)
        {
            return new(technical.Probabilities.ToArray(), "TechnicalOnlyFallback", model.Id, technical.Probabilities.ToArray());
        }
        var input = LearnedEnsembleFeatures.Build(technical, fundamental, model.Options.ProbabilityFloor);
        var context = new MLContext(model.Options.Seed);
        using var memory = new MemoryStream(model.Pipeline, false);
        var pipeline = context.Model.Load(memory, out _);
        var schema = SchemaDefinition.Create(typeof(LearnedEnsembleInput));
        schema[nameof(LearnedEnsembleInput.Features)].ColumnType = new VectorDataViewType(NumberDataViewType.Single, input.Length);
        var data = context.Data.LoadFromEnumerable(new[] { new LearnedEnsembleInput { Features = input } }, schema);
        var scores = context.Data.CreateEnumerable<LearnedEnsembleOutput>(pipeline.Transform(data), false).Single().Score;
        if (scores.Length != model.ClassOrder.Length)
        {
            throw new InvalidDataException("Native meta-predictions do not match the ordered target.");
        }
        return new(LearnedEnsembleCalibration.Apply(scores, model.InverseTemperature, model.Options.ProbabilityFloor),
            "LearnedFusion", model.Id, LearnedEnsembleCalibration.Apply(scores, 1, model.Options.ProbabilityFloor));
    }
}
