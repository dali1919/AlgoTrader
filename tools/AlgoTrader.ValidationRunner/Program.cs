using System.Text.Json;
using AlgoTrader.Prediction;
if(args.Length!=5){Console.Error.WriteLine("Usage: dotnet run --project tools/AlgoTrader.ValidationRunner -- <category> <decisions.json> <signals.json> <adjusted-prices.json> <report.json>");return 2;}
try{
    var json=new JsonSerializerOptions{PropertyNameCaseInsensitive=true,WriteIndented=true};
    var decisions=JsonSerializer.Deserialize<HistoricalDecision[]>(await File.ReadAllTextAsync(args[1]),json)??[];
    var signals=JsonSerializer.Deserialize<HistoricalSignal[]>(await File.ReadAllTextAsync(args[2]),json)??[];
    var prices=JsonSerializer.Deserialize<HistoricalPrice[]>(await File.ReadAllTextAsync(args[3]),json)??[];
    var result=HistoricalValidation.Run(args[0],decisions,signals,prices);
    await File.WriteAllTextAsync(args[4],JsonSerializer.Serialize(result,json));
    Console.WriteLine($"Saved {result.Folds.Length} folds to {args[4]}; assets={result.Instruments}; decisions={result.TotalDecisions}");
    return result.Folds.Length==0?3:0;
}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
