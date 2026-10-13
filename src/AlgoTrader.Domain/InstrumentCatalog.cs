namespace AlgoTrader.Domain;

public static class InstrumentCatalog
{
    public static void Validate(InstrumentCatalogSnapshot snapshot)
    {
        throw new NotImplementedException();
    }

    public static ResolvedResearchInstrument Resolve(InstrumentCatalogSnapshot snapshot,
        string researchAssetId, string provider, DateOnly date, string universeId = "default")
    {
        throw new NotImplementedException();
    }
}
