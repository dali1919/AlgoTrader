namespace AlgoTrader.Prediction;

public sealed class StaticForwardMoments
{
    public int Count
    {
        get;
    }
    public IReadOnlyList<int> ClassCounts
    {
        get;
    }
    public double SumNormalizedReturn
    {
        get;
    }
    public double SumSquaredNormalizedReturn
    {
        get;
    }

    public StaticForwardMoments(int count, IReadOnlyList<int> classCounts, double sumNormalizedReturn,
        double sumSquaredNormalizedReturn)
    {
        if (count < 0 || classCounts is null || classCounts.Count != 3 || classCounts.Any(value => value < 0)
            || classCounts.Sum(value => (long)value) != count || !double.IsFinite(sumNormalizedReturn)
            || !double.IsFinite(sumSquaredNormalizedReturn) || sumSquaredNormalizedReturn < 0
            || count == 0 && (sumNormalizedReturn != 0 || sumSquaredNormalizedReturn != 0)
            || count > 0 && sumSquaredNormalizedReturn + 1e-9 < sumNormalizedReturn * sumNormalizedReturn / count)
        {
            throw new ArgumentException("Finite coherent counts and return moments are required.");
        }
        Count = count;
        ClassCounts = Array.AsReadOnly(classCounts.ToArray());
        SumNormalizedReturn = sumNormalizedReturn;
        SumSquaredNormalizedReturn = sumSquaredNormalizedReturn;
    }
}
