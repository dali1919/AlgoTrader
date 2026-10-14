namespace AlgoTrader.IntegrationTests;

internal sealed class EvidenceTestClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}
