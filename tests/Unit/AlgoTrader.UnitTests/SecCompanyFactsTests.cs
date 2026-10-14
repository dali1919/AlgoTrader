using AlgoTrader.Infrastructure;
using NUnit.Framework;

namespace AlgoTrader.UnitTests;

public sealed class SecCompanyFactsTests
{
    public const string Facts = """
        {"cik":320193,"facts":{"us-gaap":{"Assets":{"units":{"USD":[
        {"val":1000,"end":"2024-09-30","accn":"0000320193-24-000123","fy":2024,"fp":"FY","form":"10-K","filed":"2024-11-01"},
        {"val":2000,"end":"2024-09-30","accn":"0000320193-25-000123","fy":2024,"fp":"FY","form":"10-K/A","filed":"2025-01-01"}]}},
        "EarningsPerShareBasic":{"units":{"USD/shares":[{"val":null,"start":"2023-10-01","end":"2024-09-30","accn":"0000320193-24-000123","filed":"2024-11-01"}]}}}}}
        """;

    [Test]
    public void Parse_OriginalFilingWithLaterRestatement_PreservesExactAccessionUnitsAndUnknownValue()
    {
        var facts = SecCompanyFactsParser.Parse(Facts, "0000320193", "0000320193-24-000123");

        Assert.That(facts, Has.Length.EqualTo(2));
        Assert.That(facts.Single(fact => fact.Name == "Assets").Value, Is.EqualTo(1000));
        Assert.That(facts.Single(fact => fact.Name == "EarningsPerShareBasic").Value, Is.Null);
        Assert.That(facts.Select(fact => fact.Unit), Is.EquivalentTo(new[] { "USD", "USD/shares" }));
        Assert.That(facts.All(fact => fact.EvidencePath.StartsWith("/facts/us-gaap/", StringComparison.Ordinal)), Is.True);
        Assert.Throws<ArgumentException>(() => SecCompanyFactsParser.Parse(Facts, "0000000001", "0000320193-24-000123"));
        Assert.Throws<ArgumentException>(() => SecCompanyFactsParser.Parse("{}", "0000320193", "0000320193-24-000123"));
    }
    [Test]
    public void Parse_ExplicitUnknownFiscalMetadata_PreservesNullWithoutRejectingKnownFact()
    {
        var payload = Facts.Replace("\"fy\":2024", "\"fy\":null", StringComparison.Ordinal).Replace("\"fp\":\"FY\"", "\"fp\":null", StringComparison.Ordinal);

        var fact = SecCompanyFactsParser.Parse(payload, "0000320193", "0000320193-24-000123").Single(item => item.Name == "Assets");

        Assert.That(fact.FiscalYear, Is.Null);
        Assert.That(fact.FiscalPeriod, Is.Null);
        Assert.That(fact.Value, Is.EqualTo(1000));
    }
}
