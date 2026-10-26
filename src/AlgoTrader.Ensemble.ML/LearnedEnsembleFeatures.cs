using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public static class LearnedEnsembleFeatures
{
    public static string[] Names(string[] classes) => new[] { "Technical", "Fundamental" }
        .SelectMany(engine => classes.Take(classes.Length - 1).Select(name => $"{engine}.logRatio[{name}/{classes[^1]}]")).ToArray();

    public static float[] Build(MulticlassEngineSignal technical, MulticlassEngineSignal fundamental, double floor)
    {
        ArgumentNullException.ThrowIfNull(technical);
        ArgumentNullException.ThrowIfNull(fundamental);
        technical.Validate();
        fundamental.Validate();
        if (technical.Symbol != fundamental.Symbol || technical.TargetId != fundamental.TargetId
            || technical.HorizonSessions != fundamental.HorizonSessions || technical.Currency != fundamental.Currency
            || technical.DecisionAt != fundamental.DecisionAt || !technical.ClassOrder.SequenceEqual(fundamental.ClassOrder)
            || technical.Engine != "Technical" || fundamental.Engine != "Fundamental"
            || !double.IsFinite(floor) || floor is <= 0 or >= 0.01)
        {
            throw new ArgumentException("Explicit technical/fundamental roles and a valid probability floor are required.");
        }
        return new[] { technical, fundamental }.SelectMany(signal => signal.Probabilities.Take(signal.Probabilities.Length - 1)
            .Select(value => (float)(Math.Log(Math.Max(floor, value)) - Math.Log(Math.Max(floor, signal.Probabilities[^1]))))).ToArray();
    }
}
