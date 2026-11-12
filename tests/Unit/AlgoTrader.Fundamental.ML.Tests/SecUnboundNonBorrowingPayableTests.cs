using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecUnboundNonBorrowingPayableTests
{
    private static (string Parent, string Child, decimal Weight)[] Edges(string caption) =>
    [
        .. DebtTestSource.Edges(),
        ("LiabilitiesCurrent", caption, 1)
    ];

    [TestCase("AccountsPayableRelatedPartiesCurrent")]
    [TestCase("TaxesPayableCurrent")]
    [TestCase("InterestPayableCurrent")]
    public void Resolve_UnboundNonBorrowingPayable_QualifiesReportedDebtWithoutSolvingResidual(string caption)
    {
        var amounts = DebtTestSource.Amounts();
        amounts["LiabilitiesCurrent"] = 550;
        amounts["StockholdersEquity"] = 550;

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts),
            DebtTestSource.Capture(DebtTestSource.Network(Edges(caption)), DebtTestSource.Instance(amounts)));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Reason, Does.Contain("UnboundNonDebt:us-gaap_" + caption));
        Assert.That(result.Components, Is.EquivalentTo(new[] { "us-gaap_ShortTermBorrowings", "us-gaap_LongTermDebtNoncurrent" }));
    }

    [TestCase("AccountsPayableRelatedPartiesCurrent")]
    [TestCase("TaxesPayableCurrent")]
    [TestCase("InterestPayableCurrent")]
    public void Resolve_ReportedNonBorrowingPayable_ReconcilesWithoutAddingItToDebt(string caption)
    {
        var amounts = DebtTestSource.Amounts();
        amounts[caption] = 50;
        amounts["OtherLiabilitiesCurrent"] = 350;

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts),
            DebtTestSource.Capture(DebtTestSource.Network(Edges(caption)), DebtTestSource.Instance(amounts)));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Reason, Does.Not.Contain("UnboundNonDebt"));
    }

    [TestCase("NotesPayableCurrent")]
    [TestCase("NotesPayableRelatedPartiesCurrent")]
    [TestCase("OperatingLeaseLiabilityCurrent")]
    public void Resolve_MissingBorrowingOrLeasePayable_RemainsQuarantined(string caption)
    {
        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(
            DebtTestSource.Network(Edges(caption)), DebtTestSource.Instance())).Debt, Is.Null);
    }

    [TestCase("AccountsPayableRelatedPartiesCurrent")]
    [TestCase("TaxesPayableCurrent")]
    [TestCase("InterestPayableCurrent")]
    public void Resolve_UnboundPayableWithChildren_RemainsQuarantined(string caption)
    {
        var edges = Edges(caption).Append((caption, "LongTermDebtCurrent", 1m)).ToArray();

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(
            DebtTestSource.Network(edges), DebtTestSource.Instance())).Debt, Is.Null);
    }

    [TestCase("AccountsPayableRelatedPartiesCurrent")]
    [TestCase("TaxesPayableCurrent")]
    [TestCase("InterestPayableCurrent")]
    public void Resolve_ConflictingNonBorrowingPayable_RemainsQuarantined(string caption)
    {
        var extra = $"<g:{caption} contextRef='c' unitRef='usd' decimals='INF'>1</g:{caption}><g:{caption} contextRef='c' unitRef='usd' decimals='INF'>2</g:{caption}>";

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(
            DebtTestSource.Network(Edges(caption)), DebtTestSource.Instance(extra: extra))).Debt, Is.Null);
    }

    [Test]
    public void Resolve_CustomNonBorrowingLikeName_RemainsQuarantined()
    {
        var network = DebtTestSource.Network(Edges("TaxesPayableCurrent")).Replace("us-gaap_TaxesPayableCurrent", "issuer_TaxesPayableCurrent");

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(network, DebtTestSource.Instance())).Debt, Is.Null);
    }
}
