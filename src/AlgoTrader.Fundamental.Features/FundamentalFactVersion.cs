namespace AlgoTrader.Fundamental.Features;

public sealed record FundamentalFactVersion(string Issuer, string Concept, string Unit,
    DateOnly? PeriodStart, DateOnly PeriodEnd, double Value, DateTimeOffset AvailableFrom,
    DateTimeOffset FirstObservedAt, string Version, string SourceHash);
