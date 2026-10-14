using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AlgoTrader.Domain;

namespace AlgoTrader.Infrastructure;

public static class SecCompanyFactsParser
{
    public static CorporateFact[] Parse(string json, string issuerCik, string accession)
    {
        if (!Regex.IsMatch(issuerCik, "^[0-9]{10}$") || !Regex.IsMatch(accession, "^[0-9]{10}-[0-9]{2}-[0-9]{6}$"))
        {
            throw new ArgumentException("Invalid SEC issuer or accession.");
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("cik", out var cik) || cik.GetInt64().ToString("D10", CultureInfo.InvariantCulture) != issuerCik
                || !root.TryGetProperty("facts", out var namespaces) || namespaces.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("Company facts do not match the requested SEC issuer.");
            }
            var facts = new List<CorporateFact>();
            foreach (var taxonomy in namespaces.EnumerateObject())
            {
                foreach (var concept in taxonomy.Value.EnumerateObject())
                {
                    foreach (var unit in concept.Value.GetProperty("units").EnumerateObject())
                    {
                        var ordinal = 0;
                        foreach (var row in unit.Value.EnumerateArray())
                        {
                            var evidencePath = $"/facts/{Escape(taxonomy.Name)}/{Escape(concept.Name)}/units/{Escape(unit.Name)}/{ordinal++}";
                            if (row.GetProperty("accn").GetString() != accession)
                            {
                                continue;
                            }
                            var end = DateOnly.ParseExact(row.GetProperty("end").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                            var filed = DateOnly.ParseExact(row.GetProperty("filed").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                            var start = row.TryGetProperty("start", out var from) ? DateOnly.ParseExact(from.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture) : (DateOnly?)null;
                            var value = row.TryGetProperty("val", out var amount) && amount.ValueKind != JsonValueKind.Null ? amount.GetDecimal() : (decimal?)null;
                            if (start > end || end > filed || string.IsNullOrWhiteSpace(unit.Name))
                            {
                                throw new ArgumentException("Invalid financial fact period or unit.");
                            }
                            facts.Add(new(taxonomy.Name, concept.Name, value, unit.Name, start, end, filed, accession,
                                row.TryGetProperty("fy", out var fiscalYear) && fiscalYear.ValueKind != JsonValueKind.Null ? fiscalYear.GetInt32() : null,
                                row.TryGetProperty("fp", out var fiscalPeriod) ? fiscalPeriod.GetString() : null, evidencePath));
                            if (facts.Count > 100000)
                            {
                                throw new ArgumentException("SEC facts exceed the configured bounded source profile.");
                            }
                        }
                    }
                }
            }
            return facts.OrderBy(fact => fact.EvidencePath, StringComparer.Ordinal).ToArray();
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or FormatException or KeyNotFoundException or OverflowException)
        {
            throw new ArgumentException("Invalid SEC company facts payload.", exception);
        }
    }

    private static string Escape(string value) => value.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);
}
