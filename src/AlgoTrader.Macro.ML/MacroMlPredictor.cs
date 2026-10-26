using System.Text.Json;
using AlgoTrader.MachineLearning;
using Microsoft.ML;

namespace AlgoTrader.Macro.ML;

public sealed class MacroMlPredictor
{
    private readonly MacroMlModel _model;
    private readonly MLContext _context;
    private readonly ITransformer _pipeline;

    public MacroMlPredictor(MacroMlModel model)
    {
        model.Options.Validate();
        if (model.Id != MacroMlModel.ComputeId(model) || model.TrainingKnowledgeThrough >= model.CalibrationStart
            || model.CalibrationStart > model.KnowledgeThrough || !double.IsFinite(model.InverseTemperature) || model.InverseTemperature is < .05 or > 5
            || model.TrainingClassCounts.Length != model.Options.ClassOrder.Length || model.TrainingClassCounts.Any(value => value < model.Options.MinimumClassSupport)
            || model.CalibrationClassCounts.Length != model.Options.ClassOrder.Length)
        {
            throw new ArgumentException("An intact calibrated native macro artifact is required.");
        }
        _model = JsonSerializer.Deserialize<MacroMlModel>(JsonSerializer.Serialize(model))!;
        _context = new MLContext(model.Options.Seed);
        using var stream = new MemoryStream(_model.Pipeline, false);
        _pipeline = _context.Model.Load(stream, out _);
    }

    public MulticlassEngineSignal Predict(MacroMlFeatures features)
    {
        features.Validate();
        if (features.SchemaId != _model.Options.SchemaId || features.DecisionAt <= _model.KnowledgeThrough
            || features.Values.Where((_, i) => i % 2 == 1).Any(value => value != 1))
        {
            throw new ArgumentException("Fresh complete point-in-time macro features after model knowledge are required; no fabricated macro forecast is issued.");
        }
        var scores = _context.Data.CreateEnumerable<MacroMlNativeOutput>(_pipeline.Transform(MacroMlNative.Data(_context,
            [new MacroMlNativeInput { Features = features.Values }], 12)), false).Single().Score;
        if (scores.Length != _model.Options.ClassOrder.Length)
        {
            throw new InvalidDataException("The native macro class order is incompatible.");
        }
        var result = new MulticlassEngineSignal("Macro", _model.Id, features.Symbol, _model.Options.TargetId, _model.Options.HorizonSessions,
            _model.Options.Currency, _model.Options.ClassOrder.ToArray(), features.DecisionAt, _model.KnowledgeThrough,
            MacroMlCalibration.Apply(scores, _model.InverseTemperature, 1e-12));
        result.Validate();
        return result;
    }
}
