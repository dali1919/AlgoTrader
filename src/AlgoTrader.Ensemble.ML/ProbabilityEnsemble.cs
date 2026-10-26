using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public static class ProbabilityEnsemble
{
    public static EnsembleForecast Combine(MulticlassEngineSignal technical, MulticlassEngineSignal? fundamental,
        double technicalWeight)
    {
        ArgumentNullException.ThrowIfNull(technical);
        technical.Validate();
        if (!double.IsFinite(technicalWeight) || technicalWeight is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(technicalWeight));
        }
        if (fundamental is null)
        {
            return new(technical.Probabilities.ToArray(), "TechnicalOnlyFallback", 1, technical.ModelId, null);
        }
        fundamental.Validate();
        if (technical.Symbol != fundamental.Symbol || technical.TargetId != fundamental.TargetId
            || technical.HorizonSessions != fundamental.HorizonSessions || technical.Currency != fundamental.Currency
            || technical.DecisionAt != fundamental.DecisionAt || !technical.ClassOrder.SequenceEqual(fundamental.ClassOrder))
        {
            throw new ArgumentException("Different targets, decisions or class schemas cannot be combined.");
        }
        var values = technical.Probabilities.Zip(fundamental.Probabilities,
            (left, right) => technicalWeight * left + (1 - technicalWeight) * right).ToArray();
        return new(values, "BothModels", technicalWeight, technical.ModelId, fundamental.ModelId);
    }
}
