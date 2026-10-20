namespace AlgoTrader.Prediction;

public sealed record DirectionalResearchModel(string Id, string FoldId, DateTimeOffset TrainingCutoff,
    string TrainingSha256, Dictionary<string, DateTimeOffset> KnowledgeLimits, int TrainingRows,
    int[] ClassCounts, DirectionalClassifier Classifier, double[] GlobalBaseline,
    Dictionary<string, double[]> AssetBaselines);
