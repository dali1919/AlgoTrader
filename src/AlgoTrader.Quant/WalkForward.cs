namespace AlgoTrader.Quant;

public static class WalkForward
{
    public static IReadOnlyList<WalkForwardFold> Generate(int sampleCount, int trainingSize, int testSize, int embargo = 0)
    {
        if (trainingSize < 30 || testSize < 1 || embargo < 0 || sampleCount < trainingSize + embargo + testSize)
        {
            throw new ArgumentException("Insufficient data for walk-forward");
        }

        var folds = new List<WalkForwardFold>();
        for (int start = 0; start + trainingSize + embargo + testSize <= sampleCount; start += testSize)
        {
            folds.Add(new(start, start + trainingSize, start + trainingSize + embargo, start + trainingSize + embargo + testSize));
        }

        return folds;
    }
}
