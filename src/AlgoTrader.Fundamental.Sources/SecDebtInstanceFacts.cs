using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace AlgoTrader.Fundamental.Sources;

internal sealed record SecDebtInstanceFacts(Dictionary<string, decimal?> Values, Dictionary<string, decimal> Radii, HashSet<string> NonNumeric)
{
    internal static Dictionary<DateOnly, SecDebtInstanceFacts> Parse(string xml, string cik)
    {
        using var input = new StringReader(xml.TrimStart('\uFEFF'));
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 64_000_000
        });
        var document = XDocument.Load(reader);
        XNamespace instance = "http://www.xbrl.org/2003/instance";
        XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
        if (document.Root?.Name != instance + "xbrl")
        {
            throw new ArgumentException("An XBRL instance document is required.");
        }
        var contexts = new Dictionary<string, DateOnly>();
        foreach (var context in document.Root.Elements(instance + "context"))
        {
            var identifier = context.Element(instance + "entity")?.Element(instance + "identifier");
            var instant = context.Element(instance + "period")?.Element(instance + "instant");
            if (identifier?.Attribute("scheme")?.Value != "http://www.sec.gov/CIK"
                || identifier.Value.PadLeft(10, '0') != cik || instant is null
                || context.Descendants(instance + "segment").Any(element => element.HasElements)
                || context.Descendants(instance + "scenario").Any(element => element.HasElements))
            {
                continue;
            }
            contexts.Add(context.Attribute("id")!.Value, DateOnly.Parse(instant.Value, CultureInfo.InvariantCulture));
        }
        var usdUnits = document.Root.Elements(instance + "unit").Where(unit =>
        {
            var measures = unit.Elements(instance + "measure").ToArray();
            if (measures.Length != 1 || unit.Elements().Count() != 1)
            {
                return false;
            }
            var parts = measures[0].Value.Split(':');
            return parts.Length == 2 && parts[1] == "USD"
                && measures[0].GetNamespaceOfPrefix(parts[0])?.NamespaceName == "http://www.xbrl.org/2003/iso4217";
        }).Select(unit => unit.Attribute("id")!.Value).ToHashSet(StringComparer.Ordinal);
        var periods = new Dictionary<DateOnly, SecDebtInstanceFacts>();
        var nils = new HashSet<(DateOnly End, string Concept)>();
        var numeric = new Dictionary<(DateOnly End, string Concept), List<(decimal? Value, decimal Radius)>>();
        foreach (var fact in document.Root.Elements())
        {
            var contextId = (string?)fact.Attribute("contextRef");
            if (contextId is null || !contexts.TryGetValue(contextId, out var end))
            {
                continue;
            }
            var prefix = fact.Name.NamespaceName.StartsWith("http://fasb.org/us-gaap/", StringComparison.Ordinal)
                ? "us-gaap" : fact.GetPrefixOfNamespace(fact.Name.Namespace);
            if (string.IsNullOrWhiteSpace(prefix))
            {
                throw new ArgumentException("Unresolved instance concept namespace.");
            }
            var concept = prefix + "_" + fact.Name.LocalName;
            if (!periods.TryGetValue(end, out var period))
            {
                period = new(new(StringComparer.Ordinal), new(StringComparer.Ordinal), new(StringComparer.Ordinal));
                periods.Add(end, period);
            }
            if (fact.Attribute("unitRef") is null
                && !decimal.TryParse(fact.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            {
                period.NonNumeric.Add(concept);
                continue;
            }
            if (!usdUnits.Contains((string?)fact.Attribute("unitRef") ?? string.Empty))
            {
                continue;
            }
            if ((string?)fact.Attribute(xsi + "nil") is "true" or "1")
            {
                nils.Add((end, concept));
                if (period.Values.ContainsKey(concept))
                {
                    period.Values[concept] = null;
                }
                continue;
            }
            decimal? value = decimal.TryParse(fact.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) ? amount : null;
            var decimals = (string?)fact.Attribute("decimals");
            var precision = (string?)fact.Attribute("precision");
            if (decimals is null && precision != "INF" || decimals is not null && precision is not null)
            {
                throw new ArgumentException("Explicit decimals or infinite precision is required; finite precision is not supported.");
            }
            decimal radius = 0;
            if (decimals is not (null or "INF"))
            {
                var digits = int.Parse(decimals, CultureInfo.InvariantCulture);
                if (digits is < -18 or > 18)
                {
                    throw new ArgumentException("Unsupported numeric accuracy.");
                }
                decimal quantum = 1;
                for (var step = 0; step < Math.Abs(digits); step++)
                {
                    quantum = digits < 0 ? quantum * 10 : quantum / 10;
                }
                radius = quantum / 2;
            }
            if (!numeric.TryGetValue((end, concept), out var duplicates))
            {
                duplicates = new();
                numeric.Add((end, concept), duplicates);
            }
            duplicates.Add((value, radius));
        }
        foreach (var (key, facts) in numeric)
        {
            var period = periods[key.End];
            var mostAccurate = facts.MinBy(fact => fact.Radius);
            // SEC EDGAR XBRL Guide 9.10: equal accuracy requires equal values;
            // otherwise every closed rounding interval must have a common overlap.
            // Keep the most accurate reported value, never an average or residual.
            var consistent = !nils.Contains(key) && facts.All(fact => fact.Value.HasValue)
                && facts.GroupBy(fact => fact.Radius).All(group => group.Select(fact => fact.Value).Distinct().Count() == 1)
                && facts.Max(fact => fact.Value!.Value - fact.Radius)
                    <= facts.Min(fact => fact.Value!.Value + fact.Radius);
            // Identical numeric values retain the previous last-reported decimal
            // representation so existing serialized proof identities remain stable.
            var reportedValue = facts.All(fact => fact.Value == mostAccurate.Value) ? facts[^1].Value : mostAccurate.Value;
            period.Values[key.Concept] = consistent ? reportedValue : null;
            period.Radii[key.Concept] = mostAccurate.Radius;
        }
        return periods;
    }
}
