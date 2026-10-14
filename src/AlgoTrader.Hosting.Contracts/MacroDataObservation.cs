namespace AlgoTrader.HostV6;

public sealed record MacroDataObservation(
    string Series,
    DateOnly ObservationDate,
    double Value,
    DateTimeOffset AvailableAtUtc,
    string Source);
