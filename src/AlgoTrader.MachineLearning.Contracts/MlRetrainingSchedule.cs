namespace AlgoTrader.MachineLearning;

public static class MlRetrainingSchedule
{
    public static bool IsDue(DateTimeOffset asOf, DateTimeOffset? lastAttemptAt) =>
        lastAttemptAt is null || asOf >= lastAttemptAt.Value.AddMonths(1);
}
