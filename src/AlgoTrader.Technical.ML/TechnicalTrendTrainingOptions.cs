namespace AlgoTrader.Technical.ML;

public sealed record TechnicalTrendTrainingOptions(int LightGbmIterations = 80, int NumberOfLeaves = 7,
    int MinimumExampleCountPerLeaf = 10, double LearningRate = .05, int NumberOfThreads = 1,
    int LogisticIterations = 100, float LogisticL1Regularization = 0, float LogisticL2Regularization = .01f,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] ControlledTrainingOptions? Stability = null)
{
    public void Validate()
    {
        Stability?.Validate();
        if (LightGbmIterations < 1 || NumberOfLeaves < 2 || MinimumExampleCountPerLeaf < 1
            || !double.IsFinite(LearningRate) || LearningRate <= 0 || NumberOfThreads < 1 || LogisticIterations < 1
            || !float.IsFinite(LogisticL1Regularization) || LogisticL1Regularization < 0
            || !float.IsFinite(LogisticL2Regularization) || LogisticL2Regularization <= 0)
        {
            throw new ArgumentException("Finite valid tree, logistic and threading parameters are required.");
        }
    }
}

