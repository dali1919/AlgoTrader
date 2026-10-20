namespace AlgoTrader.Prediction;

public sealed record DirectionalCalibrationBin(int Class, int Bin, int Count, double? MeanProbability, double? ObservedFrequency);
