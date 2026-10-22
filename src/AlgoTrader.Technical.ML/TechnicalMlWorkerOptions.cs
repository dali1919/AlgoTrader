namespace AlgoTrader.Technical.ML;

public sealed record TechnicalMlWorkerOptions(TimeSpan? PollInterval = null)
{
    public TimeSpan Interval => PollInterval ?? TimeSpan.FromDays(1);

    public void Validate()
    {
        if (Interval < TimeSpan.FromMinutes(1))
        {
            throw new ArgumentException("ML source polling must be at least one minute apart.");
        }
    }
}
