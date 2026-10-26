namespace AlgoTrader.Ensemble.ML;

public sealed record LightGbmMetaRow(LightGbmMetaInput Input, DateTimeOffset LabelAvailableAt, int Class);
