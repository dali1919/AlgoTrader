namespace AlgoTrader.Domain;

public sealed record ProviderInstrumentMapping(string InstrumentId, string Provider, string ProviderSymbol,
    DateOnly ValidFrom, DateOnly? ValidTo = null);
