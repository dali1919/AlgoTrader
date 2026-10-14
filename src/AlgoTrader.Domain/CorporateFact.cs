namespace AlgoTrader.Domain;

public sealed record CorporateFact(string Taxonomy, string Name, decimal? Value, string Unit, DateOnly? StartDate,
    DateOnly EndDate, DateOnly FiledDate, string Accession, int? FiscalYear, string? FiscalPeriod, string EvidencePath);
