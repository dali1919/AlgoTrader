namespace HistoricalQualification;

public static class QualificationAudit
{
    public static object Run(QualificationRequest request) => request.Series.Select(series =>
    {
        if (series.SourceSha256.Length != 64 || !series.SourceSha256.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Each series requires the SHA-256 of its retained source bytes.");
        }
        var identities = series.ObservedSessions.Select(date => IdentityCoverage.Resolve(request.Registry,
            series.Provider, series.Symbol, date, request.EvidenceCutoff)).ToArray();
        var securities = identities.Where(id => id is not ("Unresolved" or "Ambiguous")).Distinct().Order().ToArray();
        var coverage = string.IsNullOrWhiteSpace(series.CalendarEvidence) ? "CalendarRequired"
            : IdentityCoverage.Coverage(series.ExpectedSessions, series.ObservedSessions);
        var unresolved = identities.Count(id => id == "Unresolved");
        var ambiguous = identities.Count(id => id == "Ambiguous");
        var status = unresolved > 0 || ambiguous > 0 || securities.Length != 1 ? "IdentityQuarantine"
            : coverage != "Complete" ? "CoverageIncomplete"
            : !series.TerminalEventsResolved ? "EventsUnresolved" : "QualifiedForDeclaredScope";
        return new
        {
            series.Provider, series.Symbol, series.SourceSha256, observedRows = identities.Length,
            expectedRows = series.ExpectedSessions.Length, unresolved, ambiguous, securities, coverage, status,
            missingSessions = series.ExpectedSessions.Except(series.ObservedSessions).Order().ToArray(),
            limitation = "Historical identity reconstruction at the declared evidence cutoff; not historical ingestion or model validation"
        };
    }).ToArray();
}
