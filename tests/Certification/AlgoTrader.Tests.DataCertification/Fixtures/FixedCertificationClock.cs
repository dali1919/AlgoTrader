namespace AlgoTrader.Tests.DataCertification.Fixtures;

internal sealed class FixedCertificationClock(DateTimeOffset utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow.ToUniversalTime();
}
