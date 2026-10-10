using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using AlgoTrader.Prediction;

namespace AlgoTrader.DiscoveryRunner.Tooling;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length != 3)
        {
            Console.Error.WriteLine("Usage: dotnet run --project tools/AlgoTrader.DiscoveryRunner -- market.json documents.json report.json");
            return 2;
        }

        try
        {
            var json = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
            var prices = JsonSerializer.Deserialize<MarketObservation[]>(await File.ReadAllTextAsync(args[0]), json)
                ?? throw new InvalidDataException("Missing market observations");
            var docs = JsonSerializer.Deserialize<ResearchDocument[]>(await File.ReadAllTextAsync(args[1]), json)
                ?? throw new InvalidDataException("Missing archived documents");

            var cutoff = prices.Max(x => x.At);
            var report = DiscoveryLearningPipeline.Run(prices, docs, cutoff);
            await File.WriteAllTextAsync(args[2], JsonSerializer.Serialize(report, json));

            Console.WriteLine($"Phase A: {report.PhaseA.Cases.Length} shocks. Phase B: {report.Validation.Count} predictions, {report.Validation.TrainedModels} folds.");
            if (report.Validation.Count < 20)
                Console.Error.WriteLine("WARNING: too few out-of-sample predictions for conclusions.");

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Discovery run failed: {ex.Message}");
            return 1;
        }
    }
}
