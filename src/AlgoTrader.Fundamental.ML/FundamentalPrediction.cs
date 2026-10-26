using AlgoTrader.MachineLearning;

namespace AlgoTrader.Fundamental.ML;

public sealed record FundamentalPrediction(MulticlassEngineSignal Signal, double[] RawProbabilities);
