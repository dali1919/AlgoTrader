using System.Text.Json.Serialization;

namespace AlgoTrader.Ensemble.ML;

public sealed record LightGbmMetaOptions(MetaContextDefinition[]? Context = null, int NumberOfIterations = 80,
    int NumberOfLeaves = 7, int MinimumExampleCountPerLeaf = 10, double LearningRate = .03,
    LearnedEnsembleOptions? Partition = null, MetaTargetDefinition? TechnicalTarget = null,
    MetaTargetDefinition? FundamentalTarget = null, MetaTargetDefinition? OutputTarget = null,
    MetaCategoryDefinition[]? Categories = null, string ContextKnowledgeMode = "StrictObservedAsOf", [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MetaTargetDefinition? MacroTarget = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MacroKnowledgeMode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? ExpertSubset = null)
{
    public MetaContextDefinition[] ContextFeatures => Context ?? [];
    public MetaCategoryDefinition[] CategoryFeatures => Categories ?? [];
    public LearnedEnsembleOptions PartitionOptions => Partition ?? new();

    public void Validate()
    {
        PartitionOptions.Validate();
        if (ExpertSubset is not null && (ExpertSubset.Length == 0 || ExpertSubset.Distinct().Count() != ExpertSubset.Length
            || ExpertSubset.Any(expert => expert is not ("Technical" or "Fundamental" or "Macro"))
            || ExpertSubset.Contains("Macro") && MacroTarget is null))
        {
            throw new ArgumentException("A distinct nonempty subset of configured experts is required.");
        }
        if (ContextKnowledgeMode is not ("StrictObservedAsOf" or "HistoricalReconstruction"))
        {
            throw new ArgumentException("An explicit supported context knowledge policy is required.");
        }
        if (MacroKnowledgeMode is not (null or "StrictObservedAsOf" or "HistoricalReconstruction") || MacroTarget is null && MacroKnowledgeMode is not null)
        {
            throw new ArgumentException("Macro knowledge policy requires a declared third expert.");
        }
        MacroTarget?.Validate();
        TechnicalTarget?.Validate();
        FundamentalTarget?.Validate();
        OutputTarget?.Validate();
        if (OutputTarget is not null && TechnicalTarget is null)
        {
            throw new ArgumentException("A separate output target requires an explicit technical input target profile.");
        }
        if (CategoryFeatures.Length > 8 || CategoryFeatures.Any(item => item is null || string.IsNullOrWhiteSpace(item.Name)
            || item.MaximumAgeDays is < 1 or > 3650 || item.AllowedValues is null || item.AllowedValues.Length is < 1 or > 32
            || item.AllowedValues.Any(string.IsNullOrWhiteSpace) || item.AllowedValues.Distinct().Count() != item.AllowedValues.Length)
            || CategoryFeatures.Select(item => item.Name).Distinct().Count() != CategoryFeatures.Length
            || CategoryFeatures.Any(item => ContextFeatures.Any(context => context.Name == item.Name)))
        {
            throw new ArgumentException("Unique categorical profiles require declared values and freshness limits.");
        }
        if (NumberOfIterations < 1 || NumberOfIterations > 10000 || NumberOfLeaves is < 2 or > 1024
            || MinimumExampleCountPerLeaf < 1 || !double.IsFinite(LearningRate) || LearningRate is <= 0 or > 1
            || ContextFeatures.Length > 32 || ContextFeatures.Any(item => item is null || string.IsNullOrWhiteSpace(item.Name)
                || string.IsNullOrWhiteSpace(item.Unit) || item.MaximumAgeDays is < 1 or > 3650
                || (item.SourceTargetId is null) != (item.SourceHorizonSessions is null)
                || item.SourceTargetId is not null && (string.IsNullOrWhiteSpace(item.SourceTargetId) || item.SourceHorizonSessions < 1))
            || ContextFeatures.Select(item => item.Name).Distinct(StringComparer.Ordinal).Count() != ContextFeatures.Length)
        {
            throw new ArgumentException("Bounded LightGBM settings and unique dated context definitions are required.");
        }
    }
}
