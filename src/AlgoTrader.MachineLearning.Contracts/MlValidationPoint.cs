namespace AlgoTrader.MachineLearning;

public sealed record MlValidationPoint(string Symbol, DateTimeOffset AsOf, DateTimeOffset OutcomeKnownAt,
    bool Outcome, double CandidateProbability, double BaselineProbability, double? CurrentProbability = null);
