namespace AlgoTrader.Prediction;

public sealed record ModelDatasetManifest(string DatasetVersionId, string ContentHash, string FeatureSchemaId,
    string OutcomeDefinitionId, string CatalogVersionId, string InstrumentId, int HorizonDays, string[]? EvidenceValidationIds = null);
