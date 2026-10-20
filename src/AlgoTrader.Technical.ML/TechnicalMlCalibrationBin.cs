namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlCalibrationBin(double Lower, double Upper, int Count,
    double? MeanProbability, double? ObservedFrequency);
