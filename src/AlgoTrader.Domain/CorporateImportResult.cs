namespace AlgoTrader.Domain;

public sealed record CorporateImportResult(string RunId, CorporateReportSource[] Reports, string[] Errors, string Coverage);
