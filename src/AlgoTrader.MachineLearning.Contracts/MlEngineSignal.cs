namespace AlgoTrader.MachineLearning;

public sealed record MlEngineSignal(string EngineId, string TargetId, int HorizonSessions, string Currency,
    DateTimeOffset AsOf, DateTimeOffset ModelKnowledgeThrough, double Probability, string Origin, string ModelId);
