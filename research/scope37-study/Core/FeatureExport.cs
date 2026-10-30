using AlgoTrader.Technical.ML;
using NativeFundamental;

namespace ScopeStudy;

public static class FeatureExport
{
    public static async Task RunAsync(string input, string output)
    {
        var segments = ResearchJson.Decode<PriceSegment[]>(await File.ReadAllTextAsync(input));
        await using var destination = new StreamWriter(new FileStream(output, FileMode.CreateNew));
        foreach (var segment in segments)
        {
            var medium = TechnicalMlDataset.Build(segment.Series, new TechnicalMlProtocol(63, 0, 20));
            var longRows = TechnicalMlDataset.Build(segment.Series, new TechnicalMlProtocol(252, 0, 20));
            if (medium.Length != longRows.Length)
            {
                throw new InvalidDataException("Both horizons require identical decision features.");
            }
            for (var index = 0; index < medium.Length; index++)
            {
                var row = medium[index];
                var longRow = longRows[index];
                if (!row.Features.SequenceEqual(longRow.Features) || row.SourceSha256 != longRow.SourceSha256)
                {
                    throw new InvalidDataException("Native feature identity differs between horizons.");
                }
                await destination.WriteLineAsync(ResearchJson.Encode(new
                {
                    row.Symbol, segment = segment.Id, row.AsOf, technical = row.Features, row.SourceSha256,
                    mediumEndAt = row.LabelEndAt, mediumReturn = row.ForwardReturn,
                    longEndAt = longRow.LabelEndAt, longReturn = longRow.ForwardReturn
                }));
            }
            Console.WriteLine(segment.Id + " exported: " + medium.Length);
        }
    }
}
