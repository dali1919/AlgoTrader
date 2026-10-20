namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendClassMetrics(string Class, int Support, double BrierScore,
    double MeanProbability, double ObservedFrequency);
