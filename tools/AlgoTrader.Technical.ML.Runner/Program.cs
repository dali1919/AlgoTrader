using System.Text.Json;
using AlgoTrader.Technical.ML;
using AlgoTrader.Persistence.MachineLearning.Sqlite;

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
    Console.Error.WriteLine("Usage: Technical.ML.Runner <campaign-request.json> <new-output-directory> | --pipeline <campaign-request.json> <new-output-directory> <ml-database-path>");
    return 2;
}
var request = JsonSerializer.Deserialize<TechnicalMlCampaignRequest>(await File.ReadAllTextAsync(args[0]))
    ?? throw new InvalidDataException("A campaign request is required.");
await TechnicalMlCampaign.RunAsync(request, Path.GetFullPath(args[1]));
Console.WriteLine("Completed retrospective ML campaign; predictive advantage remains NotEstablished.");
return 0;
