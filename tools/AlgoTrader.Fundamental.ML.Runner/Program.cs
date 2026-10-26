using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoTrader.Fundamental.Research;
using AlgoTrader.MachineLearning;
using AlgoTrader.Persistence.MachineLearning.Sqlite;
using AlgoTrader.Ensemble.ML;

var metaJson = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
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
    Console.Error.WriteLine("Usage: study request.json output [db] | meta-study base options assets contexts output | meta-train rows options cutoff development model | meta-stage model db | meta-input input options db | meta-promote decision db");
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
