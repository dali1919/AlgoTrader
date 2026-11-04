using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecDebtSchemaContainerTests
{
    [TestCase("issuer_cal.xml")]
    [TestCase("issuer.xsd")]
    public void Resolve_EmbeddedCalculationWithExactFilingBindings_QualifiesDisjointDebt(string container)
    {
        var schema = $"<schema xmlns='http://www.w3.org/2001/XMLSchema'><annotation><appinfo>{DebtTestSource.Network()}</appinfo></annotation></schema>";
        var source = DebtTestSource.Capture(schema, DebtTestSource.Instance());
        source = source with { Url = source.Url.Replace("issuer_cal.xml", container, StringComparison.Ordinal) };

        var result = DebtTestSource.Resolve(sources: source);

        Assert.That(result.Status, Is.EqualTo("Qualified"));
        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.FirstObservedAt, Is.EqualTo(DebtTestSource.Observed.AddHours(1)));
    }

    [TestCase("filing")]
    [TestCase("issuer")]
    [TestCase("hash")]
    [TestCase("instance")]
    public void Resolve_SchemaWithInvalidSourceBinding_RejectsCapture(string violation)
    {
        var source = DebtTestSource.Capture(instance: DebtTestSource.Instance());
        source = source with { Url = source.Url.Replace("issuer_cal.xml", "issuer.xsd", StringComparison.Ordinal) };
        source = violation switch
        {
            "filing" => source with { Url = source.Url.Replace("24000001", "24000002", StringComparison.Ordinal) },
            "issuer" => source with { Url = source.Url.Replace("/1234567/", "/1/", StringComparison.Ordinal) },
            "hash" => source with { Sha256 = new string('0', 64) },
            "instance" => source with { InstanceUrl = source.InstanceUrl!.Replace(".xml", ".xsd", StringComparison.Ordinal) },
            _ => throw new ArgumentException("Unknown violation.")
        };

        Assert.Throws<ArgumentException>(() => DebtTestSource.Resolve(sources: source));
    }

    [Test]
    public void Resolve_SchemaUrlWithNonSchemaRoot_DoesNotQualifyDebt()
    {
        var source = DebtTestSource.Capture(instance: DebtTestSource.Instance());
        source = source with { Url = source.Url.Replace("issuer_cal.xml", "issuer.xsd", StringComparison.Ordinal) };

        var result = DebtTestSource.Resolve(sources: source);

        Assert.That(result.Debt, Is.Null);
        Assert.That(result.Status, Is.Not.EqualTo("Qualified"));
    }

    [Test]
    public void Resolve_SchemaWithoutCalculationNetwork_DoesNotQualifyDebt()
    {
        const string schema = "<schema xmlns='http://www.w3.org/2001/XMLSchema'/>";
        var source = DebtTestSource.Capture(schema, DebtTestSource.Instance());
        source = source with { Url = source.Url.Replace("issuer_cal.xml", "issuer.xsd", StringComparison.Ordinal) };

        var result = DebtTestSource.Resolve(sources: source);

        Assert.That(result.Debt, Is.Null);
        Assert.That(result.Status, Is.Not.EqualTo("Qualified"));
    }
}
