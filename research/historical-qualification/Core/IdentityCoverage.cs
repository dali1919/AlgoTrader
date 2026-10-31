namespace HistoricalQualification;

public static class IdentityCoverage
{
    public static string Resolve(SecurityInterval[] registry, string provider, string symbol, DateOnly session,
        DateTimeOffset knowledgeCutoff)
    {
        if (registry.Any(item => string.IsNullOrWhiteSpace(item.SecurityId) || string.IsNullOrWhiteSpace(item.Provider)
            || string.IsNullOrWhiteSpace(item.Symbol) || string.IsNullOrWhiteSpace(item.Evidence)
            || item.IssuerCik.Length != 10 || item.IssuerCik.Any(c => !char.IsAsciiDigit(c))
            || item.IssuerCik.All(c => c == '0') || item.From >= item.Until))
        {
            throw new ArgumentException("Dated security identities, ten-digit CIKs and explicit evidence are required.");
        }
        var matches = registry.Where(item => item.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase)
            && item.Symbol.Equals(symbol, StringComparison.OrdinalIgnoreCase) && item.From <= session && session < item.Until
            && item.EvidenceAvailableAt < knowledgeCutoff).Select(item => (item.SecurityId, item.IssuerCik)).Distinct().ToArray();
        return matches.Length switch
        {
            0 => "Unresolved",
            1 => matches[0].SecurityId,
            _ => "Ambiguous"
        };
    }

    public static string Coverage(DateOnly[] expected, DateOnly[] observed)
    {
        if (expected.Length == 0)
        {
            return "CalendarRequired";
        }
        if (expected.Distinct().Count() != expected.Length)
        {
            throw new ArgumentException("The independently supplied expected calendar must be unique.");
        }
        if (observed.Distinct().Count() != observed.Length)
        {
            return "DuplicateSessions";
        }
        if (observed.Except(expected).Any())
        {
            return "UnexpectedSessions";
        }
        return expected.Except(observed).Any() ? "MissingSessions" : "Complete";
    }
}
