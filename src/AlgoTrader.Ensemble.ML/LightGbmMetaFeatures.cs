using AlgoTrader.MachineLearning;

namespace AlgoTrader.Ensemble.ML;

public static class LightGbmMetaFeatures
{
    public static IReadOnlyList<string> AssetClasses { get; } = Array.AsReadOnly(new[] { "Equity", "ETF", "Bond", "Commodity", "Index" });

    public static string[] TechnicalClasses(string[] outputClasses, LightGbmMetaOptions options) => options.TechnicalTarget?.ClassOrder ?? outputClasses;
    public static string[] FundamentalClasses(string[] outputClasses, LightGbmMetaOptions options) => options.FundamentalTarget?.ClassOrder ?? TechnicalClasses(outputClasses, options);

    public static string[] Names(string[] classes, LightGbmMetaOptions options) =>
        TechnicalClasses(classes, options).Select(name => "Technical." + name)
            .Concat(FundamentalClasses(classes, options).Select(name => "Fundamental." + name))
            .Concat(["Fundamental.Present"])
            .Concat(options.MacroTarget is null ? [] : options.MacroTarget.ClassOrder.Select(name => "Macro." + name).Append("Macro.Present"))
            .Concat(options.ContextFeatures.SelectMany(item => new[] { item.Name + ".Value", item.Name + ".Present" }))
            .Concat(options.CategoryFeatures.SelectMany(item => item.AllowedValues.Select(value => item.Name + "." + value).Append(item.Name + ".Present")))
            .Concat(AssetClasses.Select(name => "AssetClass." + name)).ToArray();

    public static string SchemaId(string[] classes, LightGbmMetaOptions options, string targetId, int horizonSessions, string currency) => options.ExpertSubset is not null
        ? MlContentIdentity.Compute(new
        {
            BaseSchema = SchemaId(classes, options with
            {
                ExpertSubset = null
            }, targetId, horizonSessions, currency),
            options.ExpertSubset
        })
        : options.MacroTarget is not null
        ? MlContentIdentity.Compute(new
        {
            BaseSchema = SchemaId(classes, options with
            {
                MacroTarget = null,
                MacroKnowledgeMode = null
            }, targetId, horizonSessions, currency),
            options.MacroTarget,
            KnowledgeMode = options.MacroKnowledgeMode ?? "StrictObservedAsOf",
            Features = Names(classes, options)
        })
        : MlContentIdentity.Compute(new
        {
            Version = "LightGbmMetaFeatures-v1",
            TargetId = targetId,
            HorizonSessions = horizonSessions,
            Currency = currency,
            options.TechnicalTarget,
            options.FundamentalTarget,
            Classes = classes,
            Context = options.ContextFeatures,
            Categories = options.CategoryFeatures,
            options.ContextKnowledgeMode,
            Features = Names(classes, options)
        });

    public static MlFeatureSnapshot CreateSnapshot(LightGbmMetaInput input, LightGbmMetaOptions options, DateTimeOffset recordedAt)
    {
        options.Validate();
        input.Technical.Validate();
        var technical = input.Technical;
        var sourceTarget = options.TechnicalTarget ?? MetaTargetDefinition.From(technical);
        var fundamentalTarget = options.FundamentalTarget ?? sourceTarget;
        var outputTarget = options.OutputTarget ?? sourceTarget;
        var categories = input.Categories ?? [];
        if (technical.Engine != "Technical" || !sourceTarget.Matches(technical) || !AssetClasses.Contains(input.AssetClass) || input.Context is null
            || input.Origin is not ("OutOfSample" or "Prospective") || sourceTarget.Currency != outputTarget.Currency || fundamentalTarget.Currency != sourceTarget.Currency
            || input.Context.Any(item => item is null) || input.Context.Select(item => item.Name).Distinct(StringComparer.Ordinal).Count() != input.Context.Length
            || input.Context.Any(item => options.ContextFeatures.All(definition => definition.Name != item.Name))
            || categories.Any(item => item is null) || categories.Select(item => item.Name).Distinct().Count() != categories.Length
            || categories.Any(item => options.CategoryFeatures.All(definition => definition.Name != item.Name)))
        {
            throw new ArgumentException("Declared expert profiles, genuine OOF/prospective signals and unique configured context are required.");
        }
        if (input.Fundamental is not null)
        {
            input.Fundamental.Validate();
            if (input.Fundamental.Engine != "Fundamental" || !fundamentalTarget.Matches(input.Fundamental)
                || input.Fundamental.Symbol != technical.Symbol || input.Fundamental.DecisionAt != technical.DecisionAt)
            {
                throw new ArgumentException("Fundamental signals must preserve their own declared target and the shared decision cutoff.");
            }
        }
        if (input.Macro is not null)
        {
            input.Macro.Validate();
            if ((input.MacroKnowledgeMode ?? "StrictObservedAsOf") != (options.MacroKnowledgeMode ?? "StrictObservedAsOf")
                || options.MacroTarget is null || input.Macro.Engine != "Macro" || !options.MacroTarget.Matches(input.Macro)
                || input.Macro.Symbol != technical.Symbol || input.Macro.DecisionAt != technical.DecisionAt || input.Macro.Currency != outputTarget.Currency)
            {
                throw new ArgumentException("Macro signals must preserve their declared target and shared instrument/decision cutoff.");
            }
        }
        var names = Names(outputTarget.ClassOrder, options);
        if (names.Distinct().Count() != names.Length)
        {
            throw new ArgumentException("Feature names must be unambiguous across expert and context schemas.");
        }
        var values = technical.Probabilities.Select(value => (float)value).ToList();
        values.AddRange(input.Fundamental?.Probabilities.Select(value => (float)value) ?? Enumerable.Repeat(0f, fundamentalTarget.ClassOrder.Length));
        values.Add(input.Fundamental is null ? 0 : 1);
        if (options.MacroTarget is not null)
        {
            values.AddRange(input.Macro?.Probabilities.Select(value => (float)value) ?? Enumerable.Repeat(0f, options.MacroTarget.ClassOrder.Length));
            values.Add(input.Macro is null ? 0 : 1);
        }
        foreach (var definition in options.ContextFeatures)
        {
            var observation = input.Context.SingleOrDefault(item => item.Name == definition.Name);
            if (observation is not null)
            {
                ValidateDates(observation.AvailableAt, observation.ObservedAt, observation.SourceId, technical.DecisionAt, definition.MaximumAgeDays, recordedAt, options.ContextKnowledgeMode);
                if (observation.Unit != definition.Unit || observation.SourceTargetId != definition.SourceTargetId
                    || observation.SourceHorizonSessions != definition.SourceHorizonSessions || !double.IsFinite(observation.Value) || !float.IsFinite((float)observation.Value))
                {
                    throw new ArgumentException("Context must preserve finite values and declared units.");
                }
            }
            values.Add((float)(observation?.Value ?? 0));
            values.Add(observation is null ? 0 : 1);
        }
        foreach (var definition in options.CategoryFeatures)
        {
            var observation = categories.SingleOrDefault(item => item.Name == definition.Name);
            if (observation is not null)
            {
                ValidateDates(observation.AvailableAt, observation.ObservedAt, observation.SourceId, technical.DecisionAt, definition.MaximumAgeDays, recordedAt, options.ContextKnowledgeMode);
                if (observation.Values is null || observation.Values.Length == 0 || observation.Values.Distinct().Count() != observation.Values.Length
                    || observation.Values.Any(value => !definition.AllowedValues.Contains(value)))
                {
                    throw new ArgumentException("Categorical context must use the declared regime codes; ordinal substitutes are forbidden.");
                }
            }
            values.AddRange(definition.AllowedValues.Select(value => observation?.Values.Contains(value) == true ? 1f : 0f));
            values.Add(observation is null ? 0 : 1);
        }
        values.AddRange(AssetClasses.Select(name => input.AssetClass == name ? 1f : 0f));
        return MlFeatureSnapshot.Create(LightGbmMetaModel.Engine, technical.Symbol, technical.DecisionAt, recordedAt,
            SchemaId(outputTarget.ClassOrder, options, outputTarget.TargetId, outputTarget.HorizonSessions, outputTarget.Currency), MlContentIdentity.Compute(input), values.ToArray());
    }

    public static float[] ApplyExpertMask(float[] values, string[] names, LightGbmMetaOptions options)
    {
        options.Validate();
        if (values.Length != names.Length)
        {
            throw new ArgumentException("Aligned native features and names are required.");
        }
        var output = values.ToArray();
        if (options.ExpertSubset is not null)
        {
            var last = Array.IndexOf(names, options.MacroTarget is null ? "Fundamental.Present" : "Macro.Present");
            if (last < 0)
            {
                throw new ArgumentException("The complete source expert schema is required before ablation.");
            }
            for (var index = 0; index <= last; index++)
            {
                if (!options.ExpertSubset.Contains(names[index].Split('.')[0]))
                {
                    output[index] = 0;
                }
            }
        }
        return output;
    }

    private static void ValidateDates(DateTimeOffset available, DateTimeOffset observed, string sourceId, DateTimeOffset decision, int maximumAgeDays, DateTimeOffset recordedAt, string knowledgeMode)
    {
        if (string.IsNullOrWhiteSpace(sourceId) || available > decision || knowledgeMode == "StrictObservedAsOf" && observed > decision || observed < available || recordedAt < observed
            || decision - available > TimeSpan.FromDays(maximumAgeDays))
        {
            throw new ArgumentException("Context requires source identity, actual observation time and point-in-time freshness.");
        }
    }
}
