namespace AlgoTrader.Fundamental.Research;

public static class CorporateIssuerRegistry
{
    private static readonly IReadOnlyDictionary<string, string> Legacy = new Dictionary<string, string>
    {
        ["AAPL"] = "0000320193",
        ["XOM"] = "0000034088"
    };

    public static string Resolve(string symbol, IReadOnlyDictionary<string, string>? issuers)
    {
        if (!(issuers ?? Legacy).TryGetValue(symbol, out var cik) || cik is null
            || cik.Length != 10 || cik.Any(character => character is < '0' or > '9')
            || cik.All(character => character == '0'))
        {
            throw new ArgumentException("Every corporate symbol requires an explicit ten-digit SEC CIK.");
        }
        return cik;
    }

    public static void Validate(IEnumerable<string> symbols, IReadOnlyDictionary<string, string>? issuers)
    {
        var identities = symbols.Select(symbol => Resolve(symbol, issuers)).ToArray();
        if (identities.Distinct(StringComparer.Ordinal).Count() != identities.Length)
        {
            throw new ArgumentException("Corporate cohorts must contain distinct issuers, not ticker aliases.");
        }
    }
}
