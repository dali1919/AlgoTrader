namespace AlgoTrader.Domain;

public sealed record ResolvedResearchInstrument(string ResearchAssetId, InstrumentDefinition Instrument,
    string ProviderSymbol, bool IsProxy, string? Rationale, string CatalogVersionId);
