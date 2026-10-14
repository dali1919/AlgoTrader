namespace AlgoTrader.Domain;

public sealed record NativeMacroVintage(string VersionId, string Series, DateOnly ObservationDate, double Value,
    DateTimeOffset AvailableAtUtc, string Source, DateTimeOffset RecordedAtUtc);
