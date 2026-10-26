using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public sealed record MetaTargetDefinition(string TargetId, int HorizonSessions, string Currency, string[] ClassOrder)
{
    public static MetaTargetDefinition From(MulticlassEngineSignal signal) => new(signal.TargetId, signal.HorizonSessions, signal.Currency, signal.ClassOrder);

    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(TargetId) || HorizonSessions < 1 || string.IsNullOrWhiteSpace(Currency)
            || ClassOrder is null || ClassOrder.Length < 2 || ClassOrder.Any(string.IsNullOrWhiteSpace) || ClassOrder.Distinct().Count() != ClassOrder.Length)
        {
            throw new ArgumentException("An explicit target, horizon, currency and ordered class schema are required.");
        }
    }

    public bool Matches(MulticlassEngineSignal signal) => TargetId == signal.TargetId && HorizonSessions == signal.HorizonSessions
        && Currency == signal.Currency && ClassOrder.SequenceEqual(signal.ClassOrder);
}
