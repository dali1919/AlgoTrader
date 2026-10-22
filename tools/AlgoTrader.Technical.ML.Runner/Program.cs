using System.Text.Json;
using AlgoTrader.Technical.ML;
using AlgoTrader.Persistence.MachineLearning.Sqlite;

var trendJson = new JsonSerializerOptions { WriteIndented = true };
trendJson.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
if (args.Length == 4 && args[0] == "--simple-window-audit")
{
    var auditRequest = JsonSerializer.Deserialize<TechnicalTrendCampaignRequest>(await File.ReadAllTextAsync(args[1]), trendJson)!;
    var auditOptions = JsonSerializer.Deserialize<TechnicalTrendSimpleLearningOptions>(await File.ReadAllTextAsync(args[2]), trendJson)!;
    await TechnicalTrendFeatureAblationStudy.AuditWindowsAsync(auditRequest, auditOptions, Path.GetFullPath(args[3]));
    return 0;
}
if (args.Length == 4 && args[0] == "--simple-ablation")
{
    var ablationRequest = JsonSerializer.Deserialize<TechnicalTrendCampaignRequest>(await File.ReadAllTextAsync(args[1]), trendJson)!;
    var ablationOptions = JsonSerializer.Deserialize<TechnicalTrendSimpleLearningOptions>(await File.ReadAllTextAsync(args[2]), trendJson)!;
    await TechnicalTrendFeatureAblationStudy.RunAsync(ablationRequest, ablationOptions, Path.GetFullPath(args[3]));
    return 0;
}
if (args.Length == 4 && args[0] == "--simple-study")
{
    var studyRequest = JsonSerializer.Deserialize<TechnicalTrendCampaignRequest>(await File.ReadAllTextAsync(args[1]), trendJson)
        ?? throw new InvalidDataException("A qualified campaign request is required.");
    var studyOptions = JsonSerializer.Deserialize<TechnicalTrendSimpleLearningOptions>(await File.ReadAllTextAsync(args[2]), trendJson)
        ?? throw new InvalidDataException("Frozen simple-learning options are required.");
    await TechnicalTrendSimpleLearningStudy.RunAsync(studyRequest, studyOptions, Path.GetFullPath(args[3]));
    return 0;
}
if (args.Length == 2 && args[0] == "--trend-defaults")
{
    var template = new TechnicalTrendCampaignRequest("replace-with-qualified-dataset-id", [], TechnicalTrendProtocol.Defaults().Select(protocol => protocol.Freeze()).ToArray(), [], DateTimeOffset.UtcNow,
        Algorithms: Enum.GetValues<TechnicalMlAlgorithm>());
    await using var templateFile = new FileStream(Path.GetFullPath(args[1]), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    await JsonSerializer.SerializeAsync(templateFile, template, trendJson);
    return 0;
}
if (args.Length == 3 && args[0] == "--trend-campaign")
{
    var trendRequest = JsonSerializer.Deserialize<TechnicalTrendCampaignRequest>(await File.ReadAllTextAsync(args[1]), trendJson)
        ?? throw new InvalidDataException("A multiclass horizon campaign request is required.");
    await TechnicalTrendCampaign.RunAsync(trendRequest, Path.GetFullPath(args[2]));
    Console.WriteLine("Completed configured multiclass horizon campaign; predictive validation remains NotEstablished.");
    return 0;
}
if (args.Length == 5 && args[0] == "--trend-predict")
{
    var models = JsonSerializer.Deserialize<TechnicalTrendModelSet>(await File.ReadAllTextAsync(args[1]))
        ?? throw new InvalidDataException("A complete horizon model manifest is required.");
    var series = JsonSerializer.Deserialize<TechnicalMlSeries>(await File.ReadAllTextAsync(args[2]))
        ?? throw new InvalidDataException("A qualified price series is required.");
    var decision = DateTimeOffset.Parse(args[3], System.Globalization.CultureInfo.InvariantCulture);
    var forecast = new TechnicalTrendAnalysisService(new TechnicalTrendPredictor()).Analyze(models, series, decision);
    await using var file = new FileStream(Path.GetFullPath(args[4]), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    await JsonSerializer.SerializeAsync(file, forecast, new JsonSerializerOptions { WriteIndented = true });
    return 0;
}
if (args.Length == 4 && args[0] == "--pipeline")
{
    var pipelineRequest = JsonSerializer.Deserialize<TechnicalMlCampaignRequest>(await File.ReadAllTextAsync(args[1]))
        ?? throw new InvalidDataException("A campaign request is required.");
    var connectionString = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(args[3]) }.ToString();
    var store = new SqliteMlResearchStore(connectionString, "technical", pipelineRequest.Protocol.TargetId);
    var result = await new TechnicalMlPipeline(store, new TechnicalMlPredictor()).RunAsync(pipelineRequest, Path.GetFullPath(args[2]));
    Console.WriteLine(JsonSerializer.Serialize(result));
    return 0;
}
if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: Technical.ML.Runner <campaign-request.json> <new-output-directory> | --pipeline <campaign-request.json> <new-output-directory> <ml-database-path> | --trend-defaults <new-template.json> | --trend-campaign <trend-request.json> <new-output-directory> | --trend-predict <modelset.json> <series.json> <decision-with-offset> <new-forecast.json>");
    return 2;
}
var request = JsonSerializer.Deserialize<TechnicalMlCampaignRequest>(await File.ReadAllTextAsync(args[0]))
    ?? throw new InvalidDataException("A campaign request is required.");
await TechnicalMlCampaign.RunAsync(request, Path.GetFullPath(args[1]));
Console.WriteLine("Completed retrospective ML campaign; predictive advantage remains NotEstablished.");
return 0;

