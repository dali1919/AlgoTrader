using AlgoTrader.MachineLearning;
using Microsoft.ML;
using Microsoft.ML.Data;

namespace AlgoTrader.Ensemble.ML;

public sealed class LearnedEnsemblePredictor
{
    public LearnedEnsemblePrediction Predict(LearnedEnsembleModel model, MulticlassEngineSignal technical,
        MulticlassEngineSignal? fundamental)
    {
        Validate(model, technical);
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

    public LearnedEnsemblePrediction[] PredictMany(LearnedEnsembleModel model, MulticlassEngineSignal[] technical,
        MulticlassEngineSignal?[] fundamental)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(technical);
        ArgumentNullException.ThrowIfNull(fundamental);
        if (technical.Length != fundamental.Length)
        {
            throw new ArgumentException("Aligned technical and fundamental batch rows are required.");
        }
        foreach (var signal in technical)
        {
            Validate(model, signal);
        }
        var indices = Enumerable.Range(0, technical.Length).Where(index => fundamental[index] is not null).ToArray();
        var results = technical.Select(signal => new LearnedEnsemblePrediction(signal.Probabilities.ToArray(),
            "TechnicalOnlyFallback", model.Id, signal.Probabilities.ToArray())).ToArray();
        if (indices.Length == 0)
        {
            return results;
        }
        var inputs = indices.Select(index => new LearnedEnsembleInput
        {
            Features = LearnedEnsembleFeatures.Build(technical[index], fundamental[index]!, model.Options.ProbabilityFloor)
        }).ToArray();
        var context = new MLContext(model.Options.Seed);
        using var memory = new MemoryStream(model.Pipeline, false);
        var pipeline = context.Model.Load(memory, out _);
        var schema = SchemaDefinition.Create(typeof(LearnedEnsembleInput));
        schema[nameof(LearnedEnsembleInput.Features)].ColumnType = new VectorDataViewType(NumberDataViewType.Single, inputs[0].Features.Length);
        var data = context.Data.LoadFromEnumerable(inputs, schema);
        var scores = context.Data.CreateEnumerable<LearnedEnsembleOutput>(pipeline.Transform(data), false).Select(row => row.Score).ToArray();
        for (var index = 0; index < indices.Length; index++)
        {
            if (scores[index].Length != model.ClassOrder.Length)
            {
                throw new InvalidDataException("Native meta-predictions do not match the ordered target.");
            }
            results[indices[index]] = new(LearnedEnsembleCalibration.Apply(scores[index], model.InverseTemperature, model.Options.ProbabilityFloor),
                "LearnedFusion", model.Id, LearnedEnsembleCalibration.Apply(scores[index], 1, model.Options.ProbabilityFloor));
        }
        return results;
    }

    private static void Validate(LearnedEnsembleModel model, MulticlassEngineSignal technical)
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
    }

}
