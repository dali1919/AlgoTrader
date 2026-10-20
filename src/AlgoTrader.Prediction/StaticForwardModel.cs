using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AlgoTrader.Prediction;

public sealed class StaticForwardModel
{
    public string Id
    {
        get;
    }
    public string Version
    {
        get;
    }
    public DateTimeOffset TrainingAsOf
    {
        get;
    }
    public DateTimeOffset TrainingKnowledgeThrough
    {
        get;
    }
    public IReadOnlyDictionary<string, DateTimeOffset> KnowledgeLimits
    {
        get;
    }
    public StaticForwardOptions Options
    {
        get;
    }
    public string TrainingDatasetSha256
    {
        get;
    }
    public StaticForwardMoments Global
    {
        get;
    }
    public IReadOnlyDictionary<string, StaticForwardMoments> Assets
    {
        get;
    }
    public IReadOnlyList<StaticForwardCell> Cells
    {
        get;
    }
    public int UnlabelledRowsExcluded
    {
        get;
    }
    public StaticForwardValidationEvidence? ValidationEvidence
    {
        get;
    }

    public StaticForwardModel(string version, DateTimeOffset trainingAsOf, DateTimeOffset trainingKnowledgeThrough,
        IReadOnlyDictionary<string, DateTimeOffset> knowledgeLimits, StaticForwardOptions options,
        string trainingDatasetSha256, StaticForwardMoments global, IReadOnlyDictionary<string, StaticForwardMoments> assets,
        IReadOnlyList<StaticForwardCell> cells, int unlabelledRowsExcluded,
        StaticForwardValidationEvidence? validationEvidence, string id = "")
    {
        StaticForwardTableFitter.ValidateOptions(options);
        StaticForwardTableFitter.ValidateEvidence(validationEvidence, trainingAsOf);
        if (trainingDatasetSha256 is null || trainingDatasetSha256.Length != 64 || !trainingDatasetSha256.All(Uri.IsHexDigit)
            || version != "static-forward-table-v1" || global is null || global.Count == 0 || assets is null || cells is null
            || knowledgeLimits is null || knowledgeLimits.Count == 0 || unlabelledRowsExcluded < 0
            || trainingKnowledgeThrough >= trainingAsOf || knowledgeLimits.Values.Any(limit => limit >= trainingAsOf)
            || assets.Any(pair => !knowledgeLimits.ContainsKey(pair.Key) || pair.Value.Count == 0)
            || assets.Values.Sum(value => (long)value.Count) != global.Count
            || Enumerable.Range(0, 3).Any(index => assets.Values.Sum(value => (long)value.ClassCounts[index]) != global.ClassCounts[index])
            || !CloseMoment(assets.Values.Select(value => value.SumNormalizedReturn), global.SumNormalizedReturn)
            || !CloseMoment(assets.Values.Select(value => value.SumSquaredNormalizedReturn), global.SumSquaredNormalizedReturn)
            || cells.Any(cell => !assets.ContainsKey(cell.AssetId) || cell.Bin < 0 || cell.Bin > 4 || cell.Moments.Count == 0
                || cell.Moments.Count > assets[cell.AssetId].Count)
            || cells.Select(cell => (cell.AssetId, cell.Bin, cell.Regime)).Distinct().Count() != cells.Count)
        {
            throw new ArgumentException("A valid versioned chronological table artifact is required.");
        }
        Version = version;
        TrainingAsOf = trainingAsOf;
        TrainingKnowledgeThrough = trainingKnowledgeThrough;
        KnowledgeLimits = new ReadOnlyDictionary<string, DateTimeOffset>(knowledgeLimits.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
        Options = options with
        {
        };
        TrainingDatasetSha256 = trainingDatasetSha256;
        Global = global;
        Assets = new ReadOnlyDictionary<string, StaticForwardMoments>(assets.OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
        Cells = Array.AsReadOnly(cells.OrderBy(cell => cell.AssetId, StringComparer.Ordinal).ThenBy(cell => cell.Bin)
            .ThenBy(cell => cell.Regime, StringComparer.Ordinal).ToArray());
        UnlabelledRowsExcluded = unlabelledRowsExcluded;
        ValidationEvidence = validationEvidence;
        Id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            Version,
            TrainingAsOf,
            TrainingKnowledgeThrough,
            KnowledgeLimits,
            Options,
            TrainingDatasetSha256,
            Global,
            Assets,
            Cells,
            UnlabelledRowsExcluded,
            ValidationEvidence
        }))));
        if (!string.IsNullOrEmpty(id) && id != Id)
        {
            throw new ArgumentException("Artifact content differs from its recorded SHA-256 identity.");
        }
    }
    private static bool CloseMoment(IEnumerable<double> components, double expected)
    {
        var values = components.ToArray();
        return Math.Abs(values.Sum() - expected) <= 1e-10 * Math.Max(1, values.Sum(Math.Abs));
    }

}
