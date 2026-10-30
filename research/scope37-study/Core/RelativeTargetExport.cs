using System.Security.Cryptography;
using AlgoTrader.Technical.ML;
using NativeFundamental;

namespace ScopeStudy;

public static class RelativeTargetExport
{
    public static async Task RunAsync(string segmentsPath, string benchmarkPath, string originalRowsPath, string output)
    {
        var target = StudyTarget.Resolve("MediumRelativeSPY");
        var segments = ResearchJson.Decode<PriceSegment[]>(await File.ReadAllTextAsync(segmentsPath));
        var benchmarkBytes = await File.ReadAllBytesAsync(benchmarkPath);
        var benchmark = ResearchJson.Decode<TechnicalMlSeries>(System.Text.Encoding.UTF8.GetString(benchmarkBytes));
        var original = (await File.ReadAllLinesAsync(originalRowsPath)).Select(ResearchJson.Decode<PreparedRow>).ToArray();
        var input = original.ToDictionary(row => (row.Symbol, row.AsOf));
        await using var destination = new StreamWriter(new FileStream(output, FileMode.CreateNew));
        var decisions = 0;
        var mature = 0;
        foreach (var segment in segments)
        {
            var rows = TechnicalMlDataset.Build(segment.Series, target.ReturnProtocol, benchmark);
            foreach (var row in rows)
            {
                if (!input.TryGetValue((row.Symbol, row.AsOf), out var accounting))
                {
                    continue;
                }
                if (accounting.Segment != segment.Id || accounting.SourceSha256 != row.SourceSha256 || !accounting.Technical.SequenceEqual(row.Features)
                    || accounting.LabelEndAt != row.LabelEndAt)
                {
                    throw new InvalidDataException("The relative experiment must retain exact original decisions, features, sources and outcome maturity.");
                }
                var relative = accounting with { ForwardReturn = row.ForwardReturn, AssetNetReturn = row.AssetNetReturn, BenchmarkReturn = row.BenchmarkReturn };
                StudyTarget.ValidateRows(target, [relative]);
                await destination.WriteLineAsync(ResearchJson.Encode(relative));
                decisions++;
                mature += row.ForwardReturn.HasValue ? 1 : 0;
            }
        }
        if (decisions != original.Length)
        {
            throw new InvalidDataException("Every original decision must receive an explicit relative outcome status.");
        }
        await File.WriteAllTextAsync(output + ".proof.json", ResearchJson.Encode(new
        {
            decisions, mature, originalDecisions = original.Length, exactDecisionAndFeatureParity = true,
            target.TargetId, target.TargetKind, target.BenchmarkSymbol, target.HorizonSessions,
            target.RoundTripCostBps, target.BenchmarkCostBps, benchmarkSha256 = Convert.ToHexString(SHA256.HashData(benchmarkBytes))
        }));
        Console.WriteLine(decisions + " decisions, " + mature + " native relative labels exported");
    }
}
