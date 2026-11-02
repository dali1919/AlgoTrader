using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecDebtInstanceTests
{
    [Test]
    public void Resolve_ConsolidatedInstantUsdInstance_QualifiesExactPartition()
    {
        var result = DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: DebtTestSource.Instance()));

        Assert.That(result.Status, Is.EqualTo("Qualified"));
        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.FirstObservedAt, Is.EqualTo(DebtTestSource.Observed.AddHours(1)));
    }

    [TestCase("issuer")]
    [TestCase("currency")]
    [TestCase("duration")]
    [TestCase("dimensional")]
    public void Resolve_IneligibleContextOrUnit_DoesNotFallBackToCompanyFacts(string kind)
    {
        var instance = DebtTestSource.Instance(cik: kind == "issuer" ? "0000000001" : DebtTestSource.Cik,
            currency: kind == "currency" ? "EUR" : "USD", duration: kind == "duration", dimensionalDebt: kind == "dimensional");

        var result = DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: instance));

        Assert.That(result.Debt, Is.Null);
    }

    [TestCase("different")]
    [TestCase("nil")]
    [TestCase("malformed")]
    public void Resolve_ConflictingOrInvalidDuplicateDebt_Quarantines(string kind)
    {
        var extra = kind switch
        {
            "nil" => "<g:ShortTermBorrowings contextRef='c' unitRef='usd' xsi:nil='true'/>",
            "malformed" => "<g:ShortTermBorrowings contextRef='c' unitRef='usd' decimals='INF'>not-a-number</g:ShortTermBorrowings>",
            _ => "<g:ShortTermBorrowings contextRef='c' unitRef='usd' decimals='INF'>999</g:ShortTermBorrowings>"
        };

        var result = DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: DebtTestSource.Instance(extra: extra)));

        Assert.That(result.Debt, Is.Null);
    }

    [Test]
    public void Resolve_IdenticalDuplicateDebt_PreservesValue()
    {
        var instance = DebtTestSource.Instance(extra: "<g:ShortTermBorrowings contextRef='c' unitRef='usd' decimals='INF'>100</g:ShortTermBorrowings>");

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: instance)).Debt, Is.EqualTo(1000));
    }

    [Test]
    public void Resolve_ReportedRoundingIntervals_ReconcilesWithoutChangingReportedDebt()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["OtherLiabilitiesCurrent"] = 401;
        var result = DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: DebtTestSource.Instance(amounts, "0")));

        Assert.That(result.Debt, Is.EqualTo(1000));
    }

    [Test]
    public void Resolve_OutsideReportedRoundingIntervals_Quarantines()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["OtherLiabilitiesCurrent"] = 403;
        var result = DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: DebtTestSource.Instance(amounts, "0")));

        Assert.That(result.Debt, Is.Null);
    }

    [TestCase("unknown")]
    [TestCase("99")]
    public void Resolve_InvalidAccuracy_Quarantines(string accuracy)
    {
        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: DebtTestSource.Instance(decimals: accuracy))).Debt, Is.Null);
    }

    [Test]
    public void Resolve_UnspecifiedAccuracy_DoesNotAssumeExactness()
    {
        var instance = DebtTestSource.Instance().Replace(" decimals='INF'", string.Empty);

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: instance)).Debt, Is.Null);
    }

    [Test]
    public void Resolve_FinitePrecisionWithoutDecimals_DoesNotAssumeExactness()
    {
        var instance = DebtTestSource.Instance().Replace("decimals='INF'", "precision='2'");

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: instance)).Debt, Is.Null);
    }

    [Test]
    public void Resolve_CompanyFactsDisagreesWithInstance_Quarantines()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["ShortTermBorrowings"] = 101;
        amounts["OtherLiabilitiesCurrent"] = 399;

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(instance: DebtTestSource.Instance(amounts))).Status,
            Is.EqualTo("CompanyFactsAndInstanceConflict"));
    }

    [TestCase("hash")]
    [TestCase("url")]
    [TestCase("missing")]
    public void Resolve_UnboundInstance_RejectsEvidence(string kind)
    {
        var source = DebtTestSource.Capture(instance: DebtTestSource.Instance());
        source = kind switch
        {
            "hash" => source with { InstanceSha256 = "forged" },
            "url" => source with { InstanceUrl = "https://example.com/issuer.xml" },
            _ => source with { InstanceObservedAt = null }
        };

        Assert.Throws<ArgumentException>(() => DebtTestSource.Resolve(sources: source));
    }

    [Test]
    public void Resolve_ArithmeticOverflow_QuarantinesInsteadOfCrashingIssuer()
    {
        var network = DebtTestSource.Network().Replace("weight='1'", "weight='79228162514264337593543950335'");

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(network)).Debt, Is.Null);
    }
}
