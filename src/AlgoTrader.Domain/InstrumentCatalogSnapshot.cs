namespace AlgoTrader.Domain;

public sealed record InstrumentCatalogSnapshot(string Id, InstrumentDefinition[] Instruments,
    ResearchAssetDefinition[] ResearchAssets, ProviderInstrumentMapping[] ProviderMappings,
    ResearchInstrumentBinding[] Bindings, UniverseMembership[] Memberships);
