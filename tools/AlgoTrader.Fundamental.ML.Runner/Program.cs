using System.Text.Json.Serialization;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Fundamental.Research;
using AlgoTrader.MachineLearning;
using AlgoTrader.Macro.ML;
using AlgoTrader.Persistence.MachineLearning.Sqlite;

var metaJson = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
if (args.Length == 5 && args[0] == "meta-ablation-study")
{
    var protocol = JsonSerializer.Deserialize<MetaAblationProtocol>(await File.ReadAllTextAsync(args[3]), metaJson)!;
    await MetaAblationStudy.RunAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), protocol, Path.GetFullPath(args[4]));
    return 0;
}
if (args.Length == 6 && args[0] == "macro-features")
{
    var vintages = JsonSerializer.Deserialize<NativeMacroVintage[]>(await File.ReadAllTextAsync(args[1]), metaJson)!;
    var settings = JsonSerializer.Deserialize<MacroMlOptions>(await File.ReadAllTextAsync(args[2]), metaJson)!;
    var features = new MacroMlFeatureBuilder(vintages).Build(args[3], DateTimeOffset.Parse(args[4], System.Globalization.CultureInfo.InvariantCulture), settings);
    await using var destination = new FileStream(Path.GetFullPath(args[5]), FileMode.CreateNew, FileAccess.Write);
    await JsonSerializer.SerializeAsync(destination, features, metaJson);
    return 0;
}
if (args.Length == 6 && args[0] == "macro-train")
{
    var rows = JsonSerializer.Deserialize<MacroMlTrainingRow[]>(await File.ReadAllTextAsync(args[1]), metaJson)!;
    var settings = JsonSerializer.Deserialize<MacroMlOptions>(await File.ReadAllTextAsync(args[2]), metaJson)!;
    var development = JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(args[4]), metaJson)!;
    var model = new MacroMlTrainer().Train(rows, settings, DateTimeOffset.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture), development);
    await using var destination = new FileStream(Path.GetFullPath(args[5]), FileMode.CreateNew, FileAccess.Write);
    await JsonSerializer.SerializeAsync(destination, model, metaJson);
    return 0;
}
if (args.Length == 4 && args[0] == "macro-predict")
{
    var model = JsonSerializer.Deserialize<MacroMlModel>(await File.ReadAllTextAsync(args[1]), metaJson)!;
    var features = JsonSerializer.Deserialize<MacroMlFeatures>(await File.ReadAllTextAsync(args[2]), metaJson)!;
    var signal = new MacroMlPredictor(model).Predict(features);
    await using var destination = new FileStream(Path.GetFullPath(args[3]), FileMode.CreateNew, FileAccess.Write);
    await JsonSerializer.SerializeAsync(destination, signal, metaJson);
    return 0;
}
if (args.Length == 3 && args[0] == "macro-stage")
{
    var model = JsonSerializer.Deserialize<MacroMlModel>(await File.ReadAllTextAsync(args[1]), metaJson)!;
    var store = new SqliteMlResearchStore("Data Source=" + Path.GetFullPath(args[2]), MacroMlModel.Engine, model.Options.TargetId);
    await store.InitializeAsync();
    Console.WriteLine(await new MacroMlRepository(store).StageAsync(model, DateTimeOffset.UtcNow));
    return 0;
}
if (args.Length == 7 && args[0] == "macro-meta-study")
{
    var vintages = JsonSerializer.Deserialize<NativeMacroVintage[]>(await File.ReadAllTextAsync(args[2]), metaJson)!;
    var macroOptions = JsonSerializer.Deserialize<MacroMlOptions>(await File.ReadAllTextAsync(args[3]), metaJson)!;
    var settings = JsonSerializer.Deserialize<LightGbmMetaOptions>(await File.ReadAllTextAsync(args[4]), metaJson)!;
    var assets = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(args[5]), metaJson)!;
    await MacroMetaComparisonStudy.RunAsync(Path.GetFullPath(args[1]), vintages, macroOptions, settings, assets, Path.GetFullPath(args[6]));
    return 0;
}
if (args.Length == 6 && args[0] == "meta-study")
{
    var metaOptions = JsonSerializer.Deserialize<LightGbmMetaOptions>(await File.ReadAllTextAsync(args[2]), metaJson)!;
    var assetClasses = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(args[3]), metaJson)!;
    var contextRows = JsonSerializer.Deserialize<MetaContextSnapshot[]>(await File.ReadAllTextAsync(args[4]), metaJson)!;
    await LightGbmMetaComparisonStudy.RunAsync(Path.GetFullPath(args[1]), metaOptions, assetClasses, contextRows, Path.GetFullPath(args[5]));
    return 0;
}
if (args.Length == 6 && args[0] == "meta-train")
{
    var rows = JsonSerializer.Deserialize<LightGbmMetaRow[]>(await File.ReadAllTextAsync(args[1]), metaJson)!;
    var metaOptions = JsonSerializer.Deserialize<LightGbmMetaOptions>(await File.ReadAllTextAsync(args[2]), metaJson)!;
    var development = JsonSerializer.Deserialize<string[]>(await File.ReadAllTextAsync(args[4]), metaJson)!;
    var model = new LightGbmMetaTrainer().Train(rows, metaOptions,
        DateTimeOffset.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture), development);
    await using var destination = new FileStream(Path.GetFullPath(args[5]), FileMode.CreateNew, FileAccess.Write);
    await JsonSerializer.SerializeAsync(destination, model, metaJson);
    return 0;
}
if (args.Length == 3 && args[0] == "meta-stage")
{
    var model = JsonSerializer.Deserialize<LightGbmMetaModel>(await File.ReadAllTextAsync(args[1]), metaJson)!;
    var metaStore = new SqliteMlResearchStore("Data Source=" + Path.GetFullPath(args[2]), LightGbmMetaModel.Engine, model.TargetId);
    await metaStore.InitializeAsync();
    Console.WriteLine(await new LightGbmMetaRepository(metaStore).StageAsync(model, DateTimeOffset.UtcNow));
    return 0;
}
if (args.Length == 4 && args[0] == "meta-input")
{
    var input = JsonSerializer.Deserialize<LightGbmMetaInput>(await File.ReadAllTextAsync(args[1]), metaJson)!;
    var metaOptions = JsonSerializer.Deserialize<LightGbmMetaOptions>(await File.ReadAllTextAsync(args[2]), metaJson)!;
    var snapshot = LightGbmMetaFeatures.CreateSnapshot(input, metaOptions, DateTimeOffset.UtcNow);
    var metaStore = new SqliteMlResearchStore("Data Source=" + Path.GetFullPath(args[3]), LightGbmMetaModel.Engine, metaOptions.OutputTarget?.TargetId ?? input.Technical.TargetId);
    await metaStore.InitializeAsync();
    await metaStore.SaveFeaturesAsync(snapshot);
    Console.WriteLine(snapshot.Id);
    return 0;
}
if (args.Length == 3 && args[0] == "meta-promote")
{
    var decision = JsonSerializer.Deserialize<MlPromotionDecision>(await File.ReadAllTextAsync(args[1]), metaJson)!;
    var metaStore = new SqliteMlResearchStore("Data Source=" + Path.GetFullPath(args[2]), LightGbmMetaModel.Engine, decision.TargetId);
    await metaStore.InitializeAsync();
    await metaStore.PromoteAsync(decision, decision.CurrentId, DateTimeOffset.UtcNow);
    Console.WriteLine(decision.CandidateId);
    return 0;
}
if (args.Length == 4 && args[0] == "learned-fusion")
{
    var learnedOptions = JsonSerializer.Deserialize<LearnedEnsembleOptions>(await File.ReadAllTextAsync(args[2]),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
        ?? throw new InvalidDataException("Frozen learned-fusion options are required.");
    await LearnedFusionStudy.RunAsync(Path.GetFullPath(args[1]), learnedOptions, Path.GetFullPath(args[3]));
    return 0;
}
if (args.Length == 3 && args[0] == "replay")
{
    var checkedRows = await FundamentalStudyReplay.VerifyAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
    Console.WriteLine($"Verified {checkedRows} paired native forecasts.");
    return 0;
}
if (args.Length is not (3 or 4) || args[0] != "study")
{
    Console.Error.WriteLine("Usage: meta-ablation-study base meta protocol output | macro-features vintages options symbol cutoff features | macro-train rows options cutoff development model | macro-predict model features signal | macro-stage model db | macro-meta-study base vintages macro-options meta-options assets output | study request.json output [db] | meta-study base options assets contexts output | meta-train rows options cutoff development model | meta-stage model db | meta-input input options db | meta-promote decision db");
    return 2;
}
var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
options.Converters.Add(new JsonStringEnumConverter());
var request = JsonSerializer.Deserialize<FundamentalStudyRequest>(await File.ReadAllTextAsync(args[1]), options)
    ?? throw new InvalidDataException("A frozen research request is required.");
Func<string, IMlResearchStore>? storeFactory = args.Length == 4
    ? target => new SqliteMlResearchStore("Data Source=" + Path.GetFullPath(args[3]), "fundamental", target)
    : null;
await FundamentalComparisonStudy.RunAsync(request, Path.GetFullPath(args[2]), storeFactory: storeFactory);
return 0;
