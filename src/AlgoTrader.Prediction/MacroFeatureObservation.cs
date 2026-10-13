namespace AlgoTrader.Prediction;

public sealed record MacroFeatureObservation(
    string Series,
    DateOnly ObservationDate,
    double Value,
    DateTimeOffset AvailableAt,
    string Source);
