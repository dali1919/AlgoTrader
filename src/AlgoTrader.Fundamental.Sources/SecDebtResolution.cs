namespace AlgoTrader.Fundamental.Sources;

public sealed record SecDebtResolution(string Issuer, string Accession, DateOnly PeriodEnd, string Status,
    string Reason, string? Role, string[] Components, decimal? Debt, DateTimeOffset AvailableFrom,
    DateTimeOffset FirstObservedAt, string SourceHash);
