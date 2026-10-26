using AlgoTrader.Fundamental.Research;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class CorporateIssuerRegistryTests
{
    [Test]
    public void Resolve_LegacyRequest_PreservesOriginalIssuerIdentities()
    {
        Assert.That(CorporateIssuerRegistry.Resolve("AAPL", null), Is.EqualTo("0000320193"));
        Assert.That(CorporateIssuerRegistry.Resolve("XOM", null), Is.EqualTo("0000034088"));
    }

    [Test]
    public void Resolve_ExplicitExternalIssuer_UsesDeclaredIdentity()
    {
        var issuers = new Dictionary<string, string> { ["MSFT"] = "0000789019" };

        var cik = CorporateIssuerRegistry.Resolve("MSFT", issuers);

        Assert.That(cik, Is.EqualTo("0000789019"));
        Assert.Throws<ArgumentException>(() => CorporateIssuerRegistry.Resolve("AAPL", issuers));
    }

    [TestCase("789019")]
    [TestCase("000078901x")]
    [TestCase("0000000000")]
    public void Resolve_InvalidIdentity_RejectsMapping(string cik)
    {
        var issuers = new Dictionary<string, string> { ["MSFT"] = cik };

        Assert.Throws<ArgumentException>(() => CorporateIssuerRegistry.Resolve("MSFT", issuers));
    }

    [Test]
    public void Validate_AliasedIssuerAcrossCohorts_RejectsFalseExternalIndependence()
    {
        var issuers = new Dictionary<string, string> { ["MSFT"] = "0000789019", ["OTHER"] = "0000789019" };

        Assert.Throws<ArgumentException>(() => CorporateIssuerRegistry.Validate(["MSFT", "OTHER"], issuers));
    }
}
