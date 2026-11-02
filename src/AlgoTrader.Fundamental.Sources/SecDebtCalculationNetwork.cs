using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace AlgoTrader.Fundamental.Sources;

internal sealed record SecDebtCalculationNetwork(string Role, Dictionary<string, Dictionary<string, decimal>> Children)
{
    internal static SecDebtCalculationNetwork[] Parse(string xml)
    {
        using var input = new StringReader(xml.TrimStart('\uFEFF'));
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 32_000_000
        });
        var document = XDocument.Load(reader);
        XNamespace link = "http://www.xbrl.org/2003/linkbase";
        XNamespace xlink = "http://www.w3.org/1999/xlink";
        var relationships = new List<(string Role, string Arcrole, string Parent, string Child, XElement Arc)>();
        foreach (var network in document.Descendants(link + "calculationLink"))
        {
            var role = (string?)network.Attribute(xlink + "role");
            if (string.IsNullOrWhiteSpace(role))
            {
                throw new ArgumentException("Missing calculation role.");
            }
            var locations = network.Elements(link + "loc").ToDictionary(
                element => (string?)element.Attribute(xlink + "label") ?? throw new ArgumentException("Missing locator label."),
                element => ((string?)element.Attribute(xlink + "href") ?? throw new ArgumentException("Missing locator target.")).Split('#').Last());
            foreach (var arc in network.Elements(link + "calculationArc"))
            {
                var arcrole = (string?)arc.Attribute(xlink + "arcrole");
                if (arcrole is not ("http://www.xbrl.org/2003/arcrole/summation-item" or "https://xbrl.org/2023/arcrole/summation-item"))
                {
                    continue;
                }
                relationships.Add((role, arcrole,
                    locations[(string?)arc.Attribute(xlink + "from") ?? string.Empty],
                    locations[(string?)arc.Attribute(xlink + "to") ?? string.Empty], arc));
            }
        }
        var networks = new List<SecDebtCalculationNetwork>();
        // An extended-link role may span several links. Apply priorities and prohibitions
        // across that entire base set, while keeping Calculation 1.1 and XBRL 2.1 separate.
        foreach (var network in relationships.GroupBy(item => (item.Role, item.Arcrole)))
        {
            var children = new Dictionary<string, Dictionary<string, decimal>>(StringComparer.Ordinal);
            foreach (var pair in network.GroupBy(item => (item.Parent, item.Child)))
            {
                var priority = pair.Max(item => (int?)item.Arc.Attribute("priority") ?? 0);
                var effective = pair.Where(item => ((int?)item.Arc.Attribute("priority") ?? 0) == priority).ToArray();
                if (effective.Any(item => (string?)item.Arc.Attribute("use") == "prohibited"))
                {
                    continue;
                }
                var weights = effective.Select(item => decimal.Parse(
                    (string?)item.Arc.Attribute("weight") ?? throw new ArgumentException("Missing calculation weight."),
                    CultureInfo.InvariantCulture)).Distinct().ToArray();
                if (weights.Length != 1 || weights[0] == 0 || pair.Key.Parent == pair.Key.Child)
                {
                    throw new ArgumentException("Conflicting or cyclic calculation relationship.");
                }
                if (!children.TryGetValue(pair.Key.Parent, out var values))
                {
                    values = new Dictionary<string, decimal>(StringComparer.Ordinal);
                    children.Add(pair.Key.Parent, values);
                }
                values.Add(pair.Key.Child, weights[0]);
            }
            networks.Add(new(network.Key.Role + "|" + network.Key.Arcrole, children));
        }
        return networks.ToArray();
    }
}
