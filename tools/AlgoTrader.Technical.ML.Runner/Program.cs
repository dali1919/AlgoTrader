using System.Text.Json;
using AlgoTrader.Technical.ML;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: Technical.ML.Runner <campaign-request.json> <new-output-directory>");
    return 2;
}
var request = JsonSerializer.Deserialize<TechnicalMlCampaignRequest>(await File.ReadAllTextAsync(args[0]))
    ?? throw new InvalidDataException("A campaign request is required.");
await TechnicalMlCampaign.RunAsync(request, Path.GetFullPath(args[1]));
Console.WriteLine("Completed retrospective ML campaign; predictive advantage remains NotEstablished.");
return 0;
