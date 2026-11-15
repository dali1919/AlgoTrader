using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

public sealed class SecSplitBalanceSheetTests
{
    private static string Split()
    {
        var root = DebtTestSource.Network(DebtTestSource.Edges().Where(edge => edge.Parent == "LiabilitiesAndStockholdersEquity").ToArray(),
            "https://issuer.example/Liabilities");
        var branches = DebtTestSource.Network(DebtTestSource.Edges().Where(edge => edge.Parent != "LiabilitiesAndStockholdersEquity").ToArray(),
            "https://issuer.example/AssetsAndCurrentLiabilities");
        return DebtTestSource.Combine(root, branches);
    }

    [Test]
    public void Resolve_SplitRolesWithBoundConsolidatedInstance_QualifiesExplicitBorrowings()
    {
        var resolution = DebtTestSource.Resolve(sources: DebtTestSource.Capture(Split(), DebtTestSource.Instance()));

        Assert.That(resolution.Debt, Is.EqualTo(1000));
        Assert.That(resolution.Reason, Does.Contain("SupplementalBalanceSheetBranch"));
    }

    [Test]
    public void Resolve_SplitRolesWithoutBoundInstance_RefusesUnboundContext()
    {
        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(Split())).Debt, Is.Null);
    }

    [Test]
    public void Resolve_CompetingCurrentLiabilityDefinitions_RefusesAmbiguity()
    {
        var competing = DebtTestSource.Network([
            ("LiabilitiesCurrent", "LongTermDebtCurrent", 1),
            ("LiabilitiesCurrent", "OtherLiabilitiesCurrent", 1)
        ], "https://issuer.example/OtherCurrentLiabilities");
        var network = DebtTestSource.Combine(Split(), competing);

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(network, DebtTestSource.Instance())).Debt, Is.Null);
    }

    [Test]
    public void Resolve_IncompatibleCalculationArcroles_RefusesCrossBaseSetAssembly()
    {
        var other = DebtTestSource.Network([
            ("LiabilitiesCurrent", "ShortTermBorrowings", 1),
            ("LiabilitiesCurrent", "OtherLiabilitiesCurrent", 1)
        ], "https://issuer.example/Current").Replace("http://www.xbrl.org/2003/arcrole/summation-item",
            "https://xbrl.org/2023/arcrole/summation-item", StringComparison.Ordinal);
        var root = DebtTestSource.Network(DebtTestSource.Edges().Where(edge => edge.Parent == "LiabilitiesAndStockholdersEquity").ToArray());

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(DebtTestSource.Combine(root, other), DebtTestSource.Instance())).Debt, Is.Null);
    }

    [Test]
    public void Resolve_WrongInstanceEntity_RefusesBorrowings()
    {
        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(Split(), DebtTestSource.Instance(cik: "0007654321"))).Debt, Is.Null);
    }

    [Test]
    public void Resolve_UnreconciledCurrentLiabilities_RefusesArithmeticMismatch()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["OtherLiabilitiesCurrent"] = 399;

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(Split(), DebtTestSource.Instance(amounts))).Debt, Is.Null);
    }

    [Test]
    public void Resolve_NegativeBorrowingLeaf_RefusesSignViolation()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["ShortTermBorrowings"] = -100;
        amounts["OtherLiabilitiesCurrent"] = 600;

        Assert.That(DebtTestSource.Resolve(sources: DebtTestSource.Capture(Split(), DebtTestSource.Instance(amounts))).Debt, Is.Null);
    }
}
