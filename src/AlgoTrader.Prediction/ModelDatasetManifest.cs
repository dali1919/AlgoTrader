using System.Text.Json.Serialization;

namespace AlgoTrader.Prediction;

[method: JsonConstructor]
public sealed record ModelDatasetManifest(string DatasetVersionId, string ContentHash, string FeatureSchemaId,
    string OutcomeDefinitionId, string CatalogVersionId, string InstrumentId, int HorizonDays, string[]? EvidenceValidationIds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HorizonUnit = null)
{
    public ModelDatasetManifest(string datasetVersionId, string contentHash, string featureSchemaId,
        string outcomeDefinitionId, string catalogVersionId, string instrumentId, int horizonDays, string[]? evidenceValidationIds)
        : this(datasetVersionId, contentHash, featureSchemaId, outcomeDefinitionId, catalogVersionId, instrumentId,
            horizonDays, evidenceValidationIds, null)
    {
    }
}
