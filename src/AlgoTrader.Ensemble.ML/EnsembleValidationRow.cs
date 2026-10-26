using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public sealed record EnsembleValidationRow(MulticlassEngineSignal Technical,
    MulticlassEngineSignal Fundamental, DateTimeOffset LabelAvailableAt, int Class);
