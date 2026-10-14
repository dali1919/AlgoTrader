namespace AlgoTrader.Domain;

public sealed record SecFilingDescriptor(string IssuerCik, string Accession, string Form, string PrimaryUrl,
    DateTimeOffset PublishedAtUtc, DateOnly? FiscalPeriodEnd, string PublicationBasis);
