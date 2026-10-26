using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public sealed class EnsemblePredictor
{
    public EnsembleForecast Predict(EnsembleWeightSelection model, MulticlassEngineSignal technical,
        MulticlassEngineSignal? fundamental)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(technical);
        if (model.Id != MlContentIdentity.Compute(model with
        {
            Id = string.Empty
        })
            || model.SelectionKnowledgeThrough >= technical.DecisionAt || model.TargetId != technical.TargetId
            || !model.ClassOrder.SequenceEqual(technical.ClassOrder))
        {
            throw new ArgumentException("An intact compatible ensemble selected before inference is required.");
        }
        return ProbabilityEnsemble.Combine(technical, fundamental, model.TechnicalWeight);
    }
}
