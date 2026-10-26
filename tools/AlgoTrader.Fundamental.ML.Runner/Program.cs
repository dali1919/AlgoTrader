using System.Text.Json;
using System.Text.Json.Serialization;
using AlgoTrader.Fundamental.Research;
using AlgoTrader.MachineLearning;
using AlgoTrader.Persistence.MachineLearning.Sqlite;
using AlgoTrader.Ensemble.ML;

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
    Console.Error.WriteLine("Usage: study request.json new-output-directory [ml-database-path]");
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
