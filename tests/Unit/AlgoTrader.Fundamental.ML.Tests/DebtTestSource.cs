using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using AlgoTrader.Fundamental.Sources;

namespace AlgoTrader.Fundamental.ML.Tests;

internal static class DebtTestSource
{
    internal const string Accession = "0001234567-24-000001";
    internal const string Cik = "0001234567";
    internal static readonly DateTimeOffset Observed = DateTimeOffset.Parse("2026-11-02T00:00:00Z");
    internal static Dictionary<string, decimal> Amounts() => new()
    {
        ["Assets"] = 2000, ["AssetsCurrent"] = 800, ["AssetsNoncurrent"] = 1200,
        ["LiabilitiesAndStockholdersEquity"] = 2000, ["LiabilitiesCurrent"] = 500,
        ["ShortTermBorrowings"] = 100, ["OtherLiabilitiesCurrent"] = 400,
        ["LongTermDebtNoncurrent"] = 900, ["StockholdersEquity"] = 600,
        ["LongTermDebtCurrent"] = 60, ["LongTermDebt"] = 1000
    };
    internal static (string Parent, string Child, decimal Weight)[] Edges() =>
    [
        ("Assets", "AssetsCurrent", 1), ("Assets", "AssetsNoncurrent", 1),
        ("LiabilitiesAndStockholdersEquity", "LiabilitiesCurrent", 1),
        ("LiabilitiesAndStockholdersEquity", "LongTermDebtNoncurrent", 1),
        ("LiabilitiesAndStockholdersEquity", "StockholdersEquity", 1),
        ("LiabilitiesCurrent", "ShortTermBorrowings", 1), ("LiabilitiesCurrent", "OtherLiabilitiesCurrent", 1)
    ];
    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    internal static string Json(Dictionary<string, decimal>? amounts = null, string cik = Cik,
        string changed = "", string unit = "USD", string end = "2023-12-31", string accession = Accession)
        => JsonSerializer.Serialize(new
        {
            cik = long.Parse(cik),
            facts = new Dictionary<string, object>
            {
                ["us-gaap"] = (amounts ?? Amounts()).ToDictionary(pair => pair.Key, pair => new
                {
                    units = new Dictionary<string, object>
                    {
                        [pair.Key == changed ? unit : "USD"] = new[] { new { val = pair.Value,
                            end = pair.Key == changed ? end : "2023-12-31",
                            accn = pair.Key == changed ? accession : Accession, filed = "2024-04-30", form = "10-Q" } }
                    }
                })
            }
        });
    internal static string Network((string Parent, string Child, decimal Weight)[]? edges = null,
        string role = "https://issuer.example/BalanceSheet")
    {
        var rows = edges ?? Edges();
        var locations = string.Join("", rows.SelectMany(row => new[] { row.Parent, row.Child }).Distinct()
            .Select(name => $"<l:loc x:label='{name}' x:href='taxonomy.xsd#us-gaap_{name}'/>"));
        var arcs = string.Join("", rows.Select(row => $"<l:calculationArc x:arcrole='http://www.xbrl.org/2003/arcrole/summation-item' x:from='{row.Parent}' x:to='{row.Child}' weight='{row.Weight}'/>"));
        return $"<l:linkbase xmlns:l='http://www.xbrl.org/2003/linkbase' xmlns:x='http://www.w3.org/1999/xlink'><l:calculationLink x:role='{role}'>{locations}{arcs}</l:calculationLink></l:linkbase>";
    }
    internal static string Combine(params string[] documents)
    {
        var root = XElement.Parse(documents[0]);
        foreach (var document in documents.Skip(1))
        {
            root.Add(XElement.Parse(document).Elements());
        }
        return root.ToString(SaveOptions.DisableFormatting);
    }
    internal static string Instance(Dictionary<string, decimal>? amounts = null, string decimals = "INF",
        string extra = "", string currency = "USD", string cik = Cik, bool dimensionalDebt = false, bool duration = false)
    {
        var period = duration ? "<i:startDate>2023-01-01</i:startDate><i:endDate>2023-12-31</i:endDate>" : "<i:instant>2023-12-31</i:instant>";
        var facts = string.Join("", (amounts ?? Amounts()).Select(pair => $"<g:{pair.Key} contextRef='{(dimensionalDebt && pair.Key == "ShortTermBorrowings" ? "dim" : "c")}' unitRef='usd' decimals='{decimals}'>{pair.Value}</g:{pair.Key}>"));
        return $"""
        <i:xbrl xmlns:i="http://www.xbrl.org/2003/instance" xmlns:g="http://fasb.org/us-gaap/2024" xmlns:iso="http://www.xbrl.org/2003/iso4217" xmlns:d="http://example.org/dim" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <i:context id="c"><i:entity><i:identifier scheme="http://www.sec.gov/CIK">{cik}</i:identifier></i:entity><i:period>{period}</i:period></i:context>
          <i:context id="dim"><i:entity><i:identifier scheme="http://www.sec.gov/CIK">{cik}</i:identifier><i:segment><d:member>Subsidiary</d:member></i:segment></i:entity><i:period>{period}</i:period></i:context>
          <i:unit id="usd"><i:measure>iso:{currency}</i:measure></i:unit>{facts}{extra}
        </i:xbrl>
        """;
    }
    internal static SecDebtCalculationSource Capture(string? network = null, string? instance = null, string cik = Cik)
    {
        network ??= Network();
        var prefix = $"https://www.sec.gov/Archives/edgar/data/{long.Parse(cik)}/{Accession.Replace("-", string.Empty)}/";
        return new(Accession, network, Hash(network), Observed, prefix + "issuer_cal.xml", instance,
            instance is null ? null : Hash(instance), instance is null ? null : Observed.AddHours(1), instance is null ? null : prefix + "issuer_htm.xml");
    }
    internal static SecDebtResolution Resolve(string? json = null, params SecDebtCalculationSource[] sources)
    {
        var audit = new List<SecDebtResolution>();
        FundamentalSourceParser.ParseSec(json ?? Json(), Cik, Observed.AddDays(-1), "company-hash",
            debtCalculationSources: sources, debtResolutions: audit);
        return audit.Single();
    }
}
