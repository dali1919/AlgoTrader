namespace AlgoTrader.Ensemble.ML;

public sealed record LearnedEnsemblePrediction(double[] Probabilities, string Mode, string MetaModelId, double[] RawProbabilities);
