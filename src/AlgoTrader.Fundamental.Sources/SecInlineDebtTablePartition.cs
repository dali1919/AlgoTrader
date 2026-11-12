using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace AlgoTrader.Fundamental.Sources;

internal static class SecInlineDebtTablePartition
{
    private static readonly XNamespace Instance = "http://www.xbrl.org/2003/instance";
    private static readonly XNamespace Dimension = "http://xbrl.org/2006/xbrldi";
    private static readonly XNamespace Html = "http://www.w3.org/1999/xhtml";

    internal static bool TryRead(SecDebtCalculationSource? source, string cik, DateOnly end, string concept,
        SecDebtCalculationNetwork balance, SecDebtCalculationNetwork[] networks, IReadOnlySet<string> borrowingConcepts,
        Dictionary<string, decimal?> values, out Dictionary<string, decimal> children, out string proof)
    {
        children = new(StringComparer.Ordinal);
        proof = string.Empty;
        if (source?.HtmlXml is null || source.InstanceXml is null || !values.TryGetValue(concept, out var parent)
            || !parent.HasValue || parent < 0)
        {
            return false;
        }
        var arcrole = balance.Role[(balance.Role.LastIndexOf('|') + 1)..];
        var candidates = networks.Where(network => network.Role.EndsWith("|" + arcrole, StringComparison.Ordinal)
            && network.Children.ContainsKey(concept)).ToArray();
        if (candidates.Length == 0)
        {
            return false;
        }
        var partition = candidates[0].Children[concept];
        if (partition.Count < 2 || partition.Any(child => child.Value != 1 || !borrowingConcepts.Contains(child.Key)
                || candidates.Any(network => network.Children.ContainsKey(child.Key)))
            || candidates.Any(network => network.Children[concept].Count != partition.Count
                || partition.Any(child => !network.Children[concept].TryGetValue(child.Key, out var weight) || weight != child.Value)))
        {
            return false;
        }
        try
        {
            var instance = Load(source.InstanceXml);
            var html = Load(source.HtmlXml);
            if (html.Root?.Name != Html + "html")
            {
                return false;
            }
            var contexts = Contexts(instance, cik, end);
            var htmlContexts = Contexts(html, cik, end);
            var units = UsdUnits(instance);
            units.IntersectWith(UsdUnits(html));
            var reported = new Dictionary<(string Concept, string Context), decimal?>();
            foreach (var fact in instance.Root!.Elements())
            {
                var context = (string?)fact.Attribute("contextRef");
                var unit = (string?)fact.Attribute("unitRef");
                if (context is null || !contexts.ContainsKey(context) || unit is null || !units.Contains(unit))
                {
                    continue;
                }
                var key = (Concept(fact.Name), context);
                decimal? amount = decimal.TryParse(fact.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                    && (string?)fact.Attribute(XName.Get("nil", "http://www.w3.org/2001/XMLSchema-instance")) is not ("true" or "1") ? number : null;
                if (reported.TryGetValue(key, out var previous) && previous != amount)
                {
                    amount = null;
                }
                reported[key] = amount;
            }
            var accepted = new List<Dictionary<string, decimal>>();
            foreach (var table in html.Descendants(Html + "table"))
            {
                var facts = new List<(string Concept, string Context, int Column, int Row, decimal? Value, bool Eligible, bool Dimensional)>();
                var rows = table.Descendants(Html + "tr").Where(row => row.Ancestors(Html + "table").First() == table).ToArray();
                for (var rowIndex = 0; rowIndex < rows.Length; rowIndex++)
                {
                    var column = 0;
                    foreach (var cell in rows[rowIndex].Elements().Where(element => element.Name == Html + "td" || element.Name == Html + "th"))
                    {
                        if (!int.TryParse((string?)cell.Attribute("colspan") ?? "1", out var span) || span is < 1 or > 128
                            || ((string?)cell.Attribute("rowspan") ?? "1") != "1")
                        {
                            break;
                        }
                        column += span;
                        foreach (var fact in cell.Descendants().Where(element => element.Name.LocalName == "nonFraction"
                            && element.Name.NamespaceName is "http://www.xbrl.org/2013/inlineXBRL" or "http://www.xbrl.org/2008/inlineXBRL"))
                        {
                            var context = (string?)fact.Attribute("contextRef");
                            var unit = (string?)fact.Attribute("unitRef");
                            if (context is null || !contexts.TryGetValue(context, out var aspects)
                                || !htmlContexts.TryGetValue(context, out var htmlAspects) || aspects != htmlAspects
                                || unit is null || !units.Contains(unit) || Hidden(fact))
                            {
                                continue;
                            }
                            var name = QName(fact, (string?)fact.Attribute("name") ?? string.Empty);
                            name = name.StartsWith("http://fasb.org/us-gaap/", StringComparison.Ordinal)
                                ? "us-gaap_" + name[(name.LastIndexOf('#') + 1)..] : name;
                            var amount = InlineAmount(fact);
                            if (!reported.TryGetValue((name, context), out var captured) || captured != amount)
                            {
                                amount = null;
                            }
                            facts.Add((name, context, column, rowIndex, amount, aspects.Eligible, aspects.Dimensional));
                        }
                    }
                }
                foreach (var total in facts.Where(fact => fact.Concept == concept && !fact.Dimensional
                    && fact.Eligible && fact.Value == parent))
                {
                    var contributions = facts.Where(fact => partition.ContainsKey(fact.Concept)
                        && fact.Column == total.Column && fact.Row < total.Row).ToArray();
                    if (contributions.Length != partition.Count || contributions.Select(fact => fact.Concept).Distinct().Count() != partition.Count
                        || contributions.Any(fact => !fact.Eligible || !fact.Value.HasValue || fact.Value < 0))
                    {
                        continue;
                    }
                    var firstRow = contributions.Min(fact => fact.Row);
                    // This is a separate publisher-table proof, not a cross-context XBRL calculation.
                    // Every displayed monetary row in the same period/column must belong to the explicit partition.
                    if (facts.Any(fact => fact.Column == total.Column && fact.Row >= firstRow && fact.Row < total.Row
                            && !partition.ContainsKey(fact.Concept))
                        || contributions.Sum(fact => fact.Value!.Value) != parent
                        || contributions.Any(fact => values.TryGetValue(fact.Concept, out var existing) && existing != fact.Value))
                    {
                        continue;
                    }
                    accepted.Add(contributions.ToDictionary(fact => fact.Concept, fact => fact.Value!.Value, StringComparer.Ordinal));
                }
            }
            if (accepted.Count == 0 || accepted.Any(candidate => candidate.Any(pair => accepted[0][pair.Key] != pair.Value)))
            {
                return false;
            }
            children = accepted[0];
            proof = "SupplementalInlineDebtTable:" + concept + ":" + string.Join(',', candidates.Select(network => network.Role).Order(StringComparer.Ordinal));
            return true;
        }
        catch (Exception error) when (error is XmlException or ArgumentException or FormatException or OverflowException)
        {
            return false;
        }
    }

    private static XDocument Load(string xml)
    {
        using var input = new StringReader(xml.TrimStart('\uFEFF'));
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 64_000_000
        });
        return XDocument.Load(reader);
    }

    private static HashSet<string> UsdUnits(XDocument document) => document.Descendants(Instance + "unit")
        .Where(unit => unit.Elements().Count() == 1 && unit.Element(Instance + "measure") is { } measure
            && QName(measure, measure.Value) == "http://www.xbrl.org/2003/iso4217#USD")
        .Select(unit => (string)unit.Attribute("id")!).ToHashSet(StringComparer.Ordinal);

    private static string QName(XElement element, string value)
    {
        var parts = value.Split(':');
        return parts.Length == 2 ? element.GetNamespaceOfPrefix(parts[0])?.NamespaceName + "#" + parts[1] : string.Empty;
    }

    private static string Concept(XName name) => name.NamespaceName.StartsWith("http://fasb.org/us-gaap/", StringComparison.Ordinal)
        ? "us-gaap_" + name.LocalName : name.NamespaceName + "#" + name.LocalName;

    private static Dictionary<string, (bool Eligible, bool Dimensional, string Signature)> Contexts(XDocument document, string cik, DateOnly end)
    {
        var result = new Dictionary<string, (bool, bool, string)>(StringComparer.Ordinal);
        foreach (var context in document.Descendants(Instance + "context"))
        {
            var identifier = context.Element(Instance + "entity")?.Element(Instance + "identifier");
            var period = context.Element(Instance + "period");
            if ((string?)identifier?.Attribute("scheme") != "http://www.sec.gov/CIK" || identifier.Value.PadLeft(10, '0') != cik
                || period?.Elements().Count() != 1 || (string?)period.Element(Instance + "instant") != end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
            {
                continue;
            }
            var qualifiers = context.Descendants().Where(element => element.Name == Instance + "segment" || element.Name == Instance + "scenario").SelectMany(element => element.Elements()).ToArray();
            var eligible = qualifiers.Length <= 1 && qualifiers.All(member => member.Name == Dimension + "explicitMember"
                && QName(member, (string?)member.Attribute("dimension") ?? string.Empty) is { } axis
                && axis.StartsWith("http://fasb.org/us-gaap/", StringComparison.Ordinal)
                && axis[(axis.LastIndexOf('#') + 1)..] is "ShortTermDebtTypeAxis" or "LongtermDebtTypeAxis" or "DebtInstrumentAxis"
                && !string.IsNullOrEmpty(QName(member, member.Value)));
            var signature = string.Join('|', qualifiers.Select(member => member.Name + ":" + QName(member, (string?)member.Attribute("dimension") ?? string.Empty) + ":" + QName(member, member.Value)));
            result.Add((string)context.Attribute("id")!, (eligible, qualifiers.Length > 0, signature));
        }
        return result;
    }

    private static decimal? InlineAmount(XElement fact)
    {
        var format = (string?)fact.Attribute("format");
        var transform = format is null ? null : QName(fact, format);
        if (transform is not null && (!transform.StartsWith("http://www.xbrl.org/inlineXBRL/transformation/", StringComparison.Ordinal)
            || transform[(transform.LastIndexOf('#') + 1)..] is not ("num-dot-decimal" or "numdotdecimal" or "fixed-zero")))
        {
            return null;
        }
        if (!int.TryParse((string?)fact.Attribute("scale") ?? "0", out var scale) || scale is < -18 or > 18
            || (string?)fact.Attribute("sign") is not (null or "-"))
        {
            return null;
        }
        decimal amount = 0;
        // fixed-zero is an explicit publisher transformation. The instance must independently report that zero.
        if (transform?.EndsWith("#fixed-zero", StringComparison.Ordinal) != true
            && !decimal.TryParse(fact.Value.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
        {
            return null;
        }
        for (var step = 0; step < Math.Abs(scale); step++)
        {
            amount = scale < 0 ? amount / 10 : amount * 10;
        }
        return (string?)fact.Attribute("sign") == "-" ? -amount : amount;
    }

    private static bool Hidden(XElement fact) => fact.AncestorsAndSelf().Any(element =>
    {
        var style = string.Concat(((string?)element.Attribute("style") ?? string.Empty)
            .Where(character => !char.IsWhiteSpace(character)));
        return element.Name.LocalName == "hidden" || element.Attribute("hidden") is not null
            || style.Contains("display:none", StringComparison.OrdinalIgnoreCase)
            || style.Contains("visibility:hidden", StringComparison.OrdinalIgnoreCase)
            || style.Contains("visibility:collapse", StringComparison.OrdinalIgnoreCase);
    });
}
