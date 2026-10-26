namespace AlgoTrader.MachineLearning;

public sealed record MulticlassEngineSignal(string Engine, string ModelId, string Symbol, string TargetId,
    int HorizonSessions, string Currency, string[] ClassOrder, DateTimeOffset DecisionAt,
    DateTimeOffset KnowledgeThrough, double[] Probabilities)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Engine) || string.IsNullOrWhiteSpace(ModelId)
            || string.IsNullOrWhiteSpace(Symbol) || string.IsNullOrWhiteSpace(TargetId)
            || string.IsNullOrWhiteSpace(Currency) || HorizonSessions < 1 || KnowledgeThrough >= DecisionAt
            || ClassOrder is null || ClassOrder.Length < 2 || ClassOrder.Any(string.IsNullOrWhiteSpace)
            || ClassOrder.Distinct().Count() != ClassOrder.Length || Probabilities is null
            || Probabilities.Length != ClassOrder.Length
            || Probabilities.Any(value => !double.IsFinite(value) || value < 0 || value > 1)
            || Math.Abs(Probabilities.Sum() - 1) > 1e-9)
        {
            throw new ArgumentException("Compatible, mature out-of-sample multiclass distributions are required.");
        }
    }
}
