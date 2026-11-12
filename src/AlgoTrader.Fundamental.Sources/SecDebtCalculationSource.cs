namespace AlgoTrader.Fundamental.Sources;

public sealed record SecDebtCalculationSource(string Accession, string Xml, string Sha256,
    DateTimeOffset ObservedAt, string Url, string? InstanceXml = null, string? InstanceSha256 = null,
    DateTimeOffset? InstanceObservedAt = null, string? InstanceUrl = null, string? HtmlXml = null,
    string? HtmlSha256 = null, DateTimeOffset? HtmlObservedAt = null, string? HtmlUrl = null);
