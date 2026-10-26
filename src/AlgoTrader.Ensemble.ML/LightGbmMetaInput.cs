using System.Text.Json.Serialization;
using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public sealed record LightGbmMetaInput(MulticlassEngineSignal Technical, MulticlassEngineSignal? Fundamental,
    string AssetClass, MetaContextValue[] Context, string Origin, MetaCategoryValue[]? Categories = null, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] MulticlassEngineSignal? Macro = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MacroKnowledgeMode = null);
