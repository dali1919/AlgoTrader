namespace AlgoTrader.Domain;

public sealed record TrainingDatasetSnapshot(string Id, string CatalogVersionId, string InstrumentId, string Category,
    FeatureSchemaVersion FeatureSchema, OutcomeDefinitionVersion OutcomeDefinition,
    TrainingFeatureObservation[] Observations, TrainingOutcomeLabel[] Labels);
