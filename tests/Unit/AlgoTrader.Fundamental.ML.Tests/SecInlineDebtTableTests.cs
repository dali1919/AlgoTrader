using System.Text.Json;
using System.Xml.Linq;
using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecInlineDebtTableTests
{
    private static string Table(string second = "40", string extra = "", string context = "dim", int column = 1) => $"""
        <html xmlns="http://www.w3.org/1999/xhtml" xmlns:ix="http://www.xbrl.org/2013/inlineXBRL" xmlns:g="http://fasb.org/us-gaap/2024" xmlns:d="http://example.org/dim" xmlns:iso="http://www.xbrl.org/2003/iso4217">
        <table><tr><td><ix:nonFraction name="g:CommercialPaper" contextRef="{context}" unitRef="usd">60</ix:nonFraction></td></tr>
        <tr>{(column == 2 ? "<td/>" : "")}<td><ix:nonFraction name="g:OtherShortTermBorrowings" contextRef="{context}" unitRef="usd">{second}</ix:nonFraction></td></tr>
        {extra}<tr><td><ix:nonFraction name="g:DebtCurrent" contextRef="c" unitRef="usd">100</ix:nonFraction></td></tr></table></html>
        """;

    private static SecDebtCalculationSource Capture(string? table = null, string axis = "ShortTermDebtTypeAxis", string? changedInstance = null)
    {
        var amounts = DebtTestSource.Amounts();
        amounts.Remove("ShortTermBorrowings");
        amounts["DebtCurrent"] = 100;
        var extra = "<g:CommercialPaper contextRef='dim' unitRef='usd' decimals='INF'>60</g:CommercialPaper><g:OtherShortTermBorrowings contextRef='dim' unitRef='usd' decimals='INF'>40</g:OtherShortTermBorrowings>";
        var instance = DebtTestSource.Instance(amounts, extra: extra)
            .Replace("xmlns:d=", "xmlns:di='http://xbrl.org/2006/xbrldi' xmlns:d=")
            .Replace("<d:member>Subsidiary</d:member>", $"<di:explicitMember dimension='g:{axis}'>d:BorrowingsMember</di:explicitMember>");
        instance = changedInstance ?? instance;
        var network = DebtTestSource.Combine(DebtTestSource.Network().Replace("us-gaap_ShortTermBorrowings", "us-gaap_DebtCurrent"),
            DebtTestSource.Network([("DebtCurrent", "CommercialPaper", 1), ("DebtCurrent", "OtherShortTermBorrowings", 1)], "https://issuer.example/DebtNote"));
        var source = DebtTestSource.Capture(network, instance);
        var fields = JsonSerializer.Deserialize<Dictionary<string, object>>(JsonSerializer.Serialize(source))!;
        table ??= Table();
        if (table.Contains("<table", StringComparison.Ordinal))
        {
            XNamespace instanceNamespace = "http://www.xbrl.org/2003/instance";
            var resources = string.Concat(XDocument.Parse(instance).Root!.Elements()
                .Where(element => element.Name == instanceNamespace + "context" || element.Name == instanceNamespace + "unit")
                .Select(element => element.ToString(SaveOptions.DisableFormatting)));
            table = table.Replace("<table", "<ix:resources>" + resources + "</ix:resources><table");
        }
        fields["HtmlXml"] = table;
        fields["HtmlSha256"] = DebtTestSource.Hash(table);
        fields["HtmlObservedAt"] = DebtTestSource.Observed.AddHours(2);
        fields["HtmlUrl"] = source.Url.Replace("issuer_cal.xml", "issuer.htm");
        return JsonSerializer.Deserialize<SecDebtCalculationSource>(JsonSerializer.Serialize(fields))!;
    }

    private static SecDebtResolution Resolve(SecDebtCalculationSource source)
    {
        var amounts = DebtTestSource.Amounts();
        amounts.Remove("ShortTermBorrowings");
        amounts["DebtCurrent"] = 100;
        return DebtTestSource.Resolve(DebtTestSource.Json(amounts), source);
    }

    [TestCase("ShortTermDebtTypeAxis")]
    [TestCase("LongtermDebtTypeAxis")]
    [TestCase("DebtInstrumentAxis")]
    public void Resolve_CompletePublisherTable_QualifiesExplicitPrincipalWithoutFlatteningOtherDimensions(string axis)
    {
        var result = Resolve(Capture(axis: axis));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Reason, Does.Contain("SupplementalInlineDebtTable"));
        Assert.That(result.FirstObservedAt, Is.EqualTo(DebtTestSource.Observed.AddHours(2)));
        Assert.That(result.Components, Is.EquivalentTo(new[] { "us-gaap_CommercialPaper", "us-gaap_OtherShortTermBorrowings", "us-gaap_LongTermDebtNoncurrent" }));
    }

    [TestCase("StatementBusinessSegmentsAxis")]
    [TestCase("StatementGeographicalAxis")]
    public void Resolve_EntityOrGeographicDimension_RemainsQuarantined(string axis)
    {
        Assert.That(Resolve(Capture(axis: axis)).Debt, Is.Null);
    }

    [TestCase("41")]
    [TestCase("-40")]
    [TestCase("not-a-number")]
    public void Resolve_HtmlAmountDisagreesWithInstance_RemainsQuarantined(string amount)
    {
        Assert.That(Resolve(Capture(Table(second: amount))).Debt, Is.Null);
    }

    [Test]
    public void Resolve_DifferentNumericColumn_RemainsQuarantined()
    {
        Assert.That(Resolve(Capture(Table(column: 2))).Debt, Is.Null);
    }

    [Test]
    public void Resolve_UnknownMonetaryRowInsidePartition_RemainsQuarantined()
    {
        var extra = "<tr><td><ix:nonFraction name='g:OtherLiabilitiesCurrent' contextRef='c' unitRef='usd'>400</ix:nonFraction></td></tr>";

        Assert.That(Resolve(Capture(Table(extra: extra))).Debt, Is.Null);
    }

    [Test]
    public void Resolve_MissingPublisherTable_RemainsQuarantined()
    {
        Assert.That(Resolve(Capture("<html xmlns='http://www.w3.org/1999/xhtml'/>" )).Debt, Is.Null);
    }

    [Test]
    public void Resolve_HiddenPublisherTable_RemainsQuarantined()
    {
        Assert.That(Resolve(Capture(Table().Replace("<table>", "<table style='display:none'>"))).Debt, Is.Null);
    }

    [Test]
    public void Resolve_MalformedPublisherHtml_RemainsQuarantined()
    {
        Assert.That(Resolve(Capture("<not-well-formed>" )).Debt, Is.Null);
    }
    [Test]
    public void Resolve_HtmlCurrencyDiffersFromInstance_RemainsQuarantined()
    {
        var source = Capture();
        var html = source.HtmlXml!.Replace("iso:USD", "iso:EUR");

        Assert.That(Resolve(source with { HtmlXml = html, HtmlSha256 = DebtTestSource.Hash(html) }).Debt, Is.Null);
    }

    [TestCase("hash")]
    [TestCase("url")]
    [TestCase("time")]
    public void Resolve_UnboundHtmlEvidence_Rejects(string kind)
    {
        var source = Capture();
        source = kind switch
        {
            "hash" => source with { HtmlSha256 = "forged" },
            "url" => source with { HtmlUrl = "https://example.com/issuer.htm" },
            _ => source with { HtmlObservedAt = null }
        };

        Assert.Throws<ArgumentException>(() => Resolve(source));
    }

    [Test]
    public void Resolve_UnusedHtml_PreservesExistingProofAndObservationTime()
    {
        var original = DebtTestSource.Capture(instance: DebtTestSource.Instance());
        var baseline = DebtTestSource.Resolve(sources: original);
        var html = Capture();
        var result = DebtTestSource.Resolve(sources: original with
        {
            HtmlXml = html.HtmlXml, HtmlSha256 = html.HtmlSha256,
            HtmlObservedAt = html.HtmlObservedAt, HtmlUrl = html.HtmlUrl
        });

        Assert.That(result.SourceHash, Is.EqualTo(baseline.SourceHash));
        Assert.That(result.FirstObservedAt, Is.EqualTo(baseline.FirstObservedAt));
        Assert.That(result.Debt, Is.EqualTo(baseline.Debt));
    }

    [Test]
    public void Resolve_MultipleBalanceNetworks_DoesNotReusePromotedFactsAsUnscopedEvidence()
    {
        var source = Capture();
        var balance = DebtTestSource.Network(role: "https://issuer.example/ZBalanceSheet")
            .Replace("us-gaap_ShortTermBorrowings", "us-gaap_DebtCurrent");
        var xml = DebtTestSource.Combine(source.Xml, balance);
        var result = Resolve(source with { Xml = xml, Sha256 = DebtTestSource.Hash(xml) });

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Reason, Does.Contain("SupplementalInlineDebtTable"));
        Assert.That(result.FirstObservedAt, Is.EqualTo(DebtTestSource.Observed.AddHours(2)));
    }

    [Test]
    public void Resolve_PrimaryContextDiffersFromInstance_RemainsQuarantined()
    {
        var source = Capture();
        var html = source.HtmlXml!.Replace("d:BorrowingsMember", "d:DifferentMember");

        Assert.That(Resolve(source with { HtmlXml = html, HtmlSha256 = DebtTestSource.Hash(html) }).Debt, Is.Null);
    }

    [Test]
    public void Resolve_UnsupportedTransform_RemainsQuarantined()
    {
        var html = Table().Replace("<ix:nonFraction", "<ix:nonFraction format='g:unknown'");

        Assert.That(Resolve(Capture(html)).Debt, Is.Null);
    }

    [Test]
    public void Resolve_DisplayedScale_MustMatchReportedInstanceAmount()
    {
        var html = Table().Replace(">60</ix:nonFraction>", ">6</ix:nonFraction>")
            .Replace("name=\"g:CommercialPaper\"", "name=\"g:CommercialPaper\" scale='1'");

        Assert.That(Resolve(Capture(html)).Debt, Is.EqualTo(1000));
    }

    [TestCase("visibility:hidden")]
    [TestCase("visibility:collapse")]
    public void Resolve_InlineInvisibleTable_RemainsQuarantined(string style)
    {
        Assert.That(Resolve(Capture(Table().Replace("<table>", "<table style='" + style + "'>"))).Debt, Is.Null);
    }

    [Test]
    public void Resolve_ExplicitFixedZeroTransform_UsesReportedZeroWithoutImputation()
    {
        var source = Capture();
        var instance = source.InstanceXml!.Replace("decimals='INF'>60</g:CommercialPaper>", "decimals='INF'>0</g:CommercialPaper>")
            .Replace("decimals='INF'>40</g:OtherShortTermBorrowings>", "decimals='INF'>100</g:OtherShortTermBorrowings>");
        var table = Table(second: "100").Replace("xmlns:g=", "xmlns:ixt='http://www.xbrl.org/inlineXBRL/transformation/2020-02-12' xmlns:g=")
            .Replace("name=\"g:CommercialPaper\"", "name=\"g:CommercialPaper\" format='ixt:fixed-zero'")
            .Replace(">60</ix:nonFraction>", ">—</ix:nonFraction>");
        source = Capture(table, changedInstance: instance);

        Assert.That(Resolve(source).Debt, Is.EqualTo(1000));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Resolve_DashWithoutAnAgreeingExplicitZero_RemainsQuarantined(bool declaredTransform)
    {
        var table = Table().Replace("xmlns:g=", "xmlns:ixt='http://www.xbrl.org/inlineXBRL/transformation/2020-02-12' xmlns:g=")
            .Replace(">60</ix:nonFraction>", ">—</ix:nonFraction>");
        if (declaredTransform)
        {
            table = table.Replace("name=\"g:CommercialPaper\"", "name=\"g:CommercialPaper\" format='ixt:fixed-zero'");
        }

        Assert.That(Resolve(Capture(table)).Debt, Is.Null);
    }

}
