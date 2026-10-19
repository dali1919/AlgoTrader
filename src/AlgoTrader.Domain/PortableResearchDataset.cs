namespace AlgoTrader.Domain;

public sealed record PortableResearchDataset(int SchemaVersion, AnalysisContext Context,
    InstrumentCatalogSnapshot Catalog, TrainingDatasetSnapshot Dataset, ResearchSourcePayload[] Sources);
