namespace AlgoTrader.Macro.ML;

public sealed record MacroMlTrainingRow(MacroMlFeatures Features, DateTimeOffset LabelAvailableAt, int Class);
