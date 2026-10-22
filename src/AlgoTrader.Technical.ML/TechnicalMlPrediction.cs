namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlPrediction(string Symbol, DateTimeOffset AsOf, double Probability,
    bool Outcome, DateTimeOffset OutcomeKnownAt);
