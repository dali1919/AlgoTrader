using System.Text.Json.Serialization;

namespace AlgoTrader.Domain;

public sealed record TrainingDatasetSnapshot(string Id, string CatalogVersionId, string InstrumentId, string Category,
    FeatureSchemaVersion FeatureSchema, OutcomeDefinitionVersion OutcomeDefinition,
    TrainingFeatureObservation[] Observations, TrainingOutcomeLabel[] Labels, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] TrainingEvidenceLink[]? EvidenceLinks = null);
