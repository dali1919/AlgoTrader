namespace AlgoTrader.Domain;

public sealed record ResearchInstrumentBinding(string ResearchAssetId, string InstrumentId, bool IsProxy,
    string? Rationale, DateOnly ValidFrom, DateOnly? ValidTo = null);
