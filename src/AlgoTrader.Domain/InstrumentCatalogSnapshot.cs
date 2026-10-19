using System.Text.Json.Serialization;

namespace AlgoTrader.Domain;

public sealed record InstrumentCatalogSnapshot(string Id, InstrumentDefinition[] Instruments,
    ResearchAssetDefinition[] ResearchAssets, ProviderInstrumentMapping[] ProviderMappings,
    ResearchInstrumentBinding[] Bindings, UniverseMembership[] Memberships,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ReferenceSourceVintage[]? ReferenceSources = null);
