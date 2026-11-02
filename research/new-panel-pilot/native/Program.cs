using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Sources;
using AlgoTrader.Research.NativePanelReplay;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: NativePanelReplay requests.json new-snapshots.json");
    return 2;
}
var requests = JsonSerializer.Deserialize<NativeReplayRequest[]>(await File.ReadAllTextAsync(args[0]))
    ?? throw new InvalidDataException("Native replay requests are required.");
if (requests.Length == 0 || requests.Select(row => (row.Symbol, row.DecisionAt)).Distinct().Count() != requests.Length)
{
    throw new InvalidDataException("Nonempty distinct issuer/decision requests are required.");
}
var snapshots = new List<FundamentalFeatureSnapshot>();
var sources = new Dictionary<(string Path, string Cik, string Hash, DateTimeOffset ObservedAt, string? CalculationPath, string? CalculationHash), FundamentalFactVersion[]>();
foreach (var request in requests)
{
    var key = (Path.GetFullPath(request.SourcePath), request.Cik, request.SourceHash, request.ObservedAt,
        request.DebtCalculationManifestPath is null ? null : Path.GetFullPath(request.DebtCalculationManifestPath),
        request.DebtCalculationManifestSha256);
    if (!sources.TryGetValue(key, out var facts))
    {
        var bytes = await File.ReadAllBytesAsync(key.Item1);
        var actualHash = Convert.ToHexString(SHA256.HashData(bytes));
        if (!string.Equals(actualHash, request.SourceHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Source hash mismatch.");
        }
        var calculations = await SecDebtCalculationFiles.ReadAsync(request.DebtCalculationManifestPath,
            request.DebtCalculationManifestSha256, actualHash, request.Cik);
        facts = FundamentalSourceParser.ParseSec(System.Text.Encoding.UTF8.GetString(bytes), request.Cik,
            request.ObservedAt, actualHash, debtCalculationSources: calculations);
        sources.Add(key, facts);
    }
    var snapshot = new CorporateFeatureBuilder().Build(request.Symbol, request.Cik, request.DecisionAt,
        facts, FundamentalKnowledgeMode.HistoricalReconstruction, request.MaximumAgeDays);
    snapshot.Validate();
    snapshots.Add(snapshot);
}
await using var output = new FileStream(Path.GetFullPath(args[1]), FileMode.CreateNew, FileAccess.Write);
await JsonSerializer.SerializeAsync(output, snapshots);
Console.WriteLine($"Replayed {snapshots.Count} native snapshots; no fitting or activation.");
return 0;

