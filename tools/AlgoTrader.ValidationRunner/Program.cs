using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using AlgoTrader.Prediction;

namespace AlgoTrader.ValidationRunner.Tooling;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length != 5)
        {
            Console.Error.WriteLine("Usage: dotnet run --project tools/AlgoTrader.ValidationRunner -- <category> <decisions.json> <signals.json> <adjusted-prices.json> <report.json>");
            return 2;
        }

        try
        {
            var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };
            var decisions = JsonSerializer.Deserialize<HistoricalDecision[]>(await File.ReadAllTextAsync(args[1]), json) ?? Array.Empty<HistoricalDecision>();
            var signals = JsonSerializer.Deserialize<HistoricalSignal[]>(await File.ReadAllTextAsync(args[2]), json) ?? Array.Empty<HistoricalSignal>();
            var prices = JsonSerializer.Deserialize<HistoricalPrice[]>(await File.ReadAllTextAsync(args[3]), json) ?? Array.Empty<HistoricalPrice>();

            var result = HistoricalValidation.Run(args[0], decisions, signals, prices);
            await File.WriteAllTextAsync(args[4], JsonSerializer.Serialize(result, json));

            Console.WriteLine($"Saved {result.Folds.Length} folds to {args[4]}; assets={result.Instruments}; decisions={result.TotalDecisions}");
            return result.Folds.Length == 0 ? 3 : 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
