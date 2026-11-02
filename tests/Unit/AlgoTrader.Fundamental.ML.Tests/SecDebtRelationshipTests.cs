using System.Xml.Linq;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecDebtRelationshipTests
{
    private static XElement DebtArc(XElement root)
        => root.Descendants().Single(element => element.Name.LocalName == "calculationArc"
            && (string?)element.Attribute(XName.Get("to", "http://www.w3.org/1999/xlink")) == "LongTermDebtNoncurrent");

    [Test]
    public void Resolve_DifferentWeightsAreNotEquivalent_PriorityCannotHideConflict()
    {
        var original = XElement.Parse(DebtTestSource.Network());
        DebtArc(original).SetAttributeValue("priority", 1);
        var competing = DebtTestSource.Network([("LiabilitiesAndStockholdersEquity", "LongTermDebtNoncurrent", -1)]);

        var result = DebtTestSource.Resolve(sources: DebtTestSource.Capture(DebtTestSource.Combine(original.ToString(), competing)));

        Assert.That(result.Debt, Is.Null);
    }

    [TestCase("order", "2")]
    [TestCase("id", "other-edge")]
    [TestCase("{https://issuer.example/ns}purpose", "note")]
    public void Resolve_NonEquivalentProhibition_DoesNotRemoveReportedDebt(string name, string value)
    {
        var prohibition = XElement.Parse(DebtTestSource.Network([("LiabilitiesAndStockholdersEquity", "LongTermDebtNoncurrent", 1)]));
        var arc = DebtArc(prohibition);
        arc.SetAttributeValue("priority", 1);
        arc.SetAttributeValue("use", "prohibited");
        arc.SetAttributeValue(XName.Get(name), value);

        var result = DebtTestSource.Resolve(sources: DebtTestSource.Capture(DebtTestSource.Combine(DebtTestSource.Network(), prohibition.ToString())));

        Assert.That(result.Debt, Is.EqualTo(1000));
    }

    [Test]
    public void Resolve_TypedEquivalentWeightAndDefaultOrder_ProhibitionStillApplies()
    {
        var prohibition = XElement.Parse(DebtTestSource.Network([("LiabilitiesAndStockholdersEquity", "LongTermDebtNoncurrent", 1)]));
        var arc = DebtArc(prohibition);
        arc.SetAttributeValue("priority", 1);
        arc.SetAttributeValue("use", "prohibited");
        arc.SetAttributeValue("weight", "1.00");
        arc.SetAttributeValue("order", "1.0");

        var result = DebtTestSource.Resolve(sources: DebtTestSource.Capture(DebtTestSource.Combine(DebtTestSource.Network(), prohibition.ToString())));

        Assert.That(result.Debt, Is.Null);
    }
}
