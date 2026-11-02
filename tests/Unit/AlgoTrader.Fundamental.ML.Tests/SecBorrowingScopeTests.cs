using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecBorrowingScopeTests
{
    [TestCase("LongTermNotesPayable")]
    [TestCase("ConvertibleDebtNoncurrent")]
    public void Resolve_ExplicitlyNoncurrentNote_QualifiesWithoutCurrentMaturity(string concept)
    {
        var amounts = DebtTestSource.Amounts();
        amounts[concept] = amounts["LongTermDebtNoncurrent"];
        amounts.Remove("LongTermDebtNoncurrent");
        var network = DebtTestSource.Network().Replace("#us-gaap_LongTermDebtNoncurrent", "#us-gaap_" + concept);

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(network));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Components, Does.Not.Contain("us-gaap_LongTermDebtCurrent"));
    }

    [Test]
    public void Resolve_LeaseInclusiveCurrentDebtWithoutDecomposition_Quarantines()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["DebtCurrent"] = amounts["ShortTermBorrowings"];
        amounts.Remove("ShortTermBorrowings");
        var network = DebtTestSource.Network().Replace("#us-gaap_ShortTermBorrowings", "#us-gaap_DebtCurrent");

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(network));

        Assert.That(result.Debt, Is.Null);
        Assert.That(result.Reason, Does.StartWith("MixedDebtAndLeaseScope"));
    }

    [Test]
    public void Resolve_LeaseInclusiveCurrentDebtWithDisjointChildren_ExcludesLease()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["DebtCurrent"] = 100;
        amounts["ShortTermBorrowings"] = 60;
        amounts["FinanceLeaseLiabilityCurrent"] = 40;
        var edges = DebtTestSource.Edges()
            .Select(edge => (edge.Parent, edge.Child == "ShortTermBorrowings" ? "DebtCurrent" : edge.Child, edge.Weight))
            .Concat(new[] { ("DebtCurrent", "ShortTermBorrowings", 1m), ("DebtCurrent", "FinanceLeaseLiabilityCurrent", 1m) })
            .ToArray();

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(DebtTestSource.Network(edges)));

        Assert.That(result.Debt, Is.EqualTo(960));
        Assert.That(result.Components, Does.Not.Contain("us-gaap_DebtCurrent"));
    }

    [Test]
    public void Resolve_NoncurrentNoteInCurrentBranch_RejectsClassification()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["LongTermNotesPayable"] = amounts["ShortTermBorrowings"];
        amounts.Remove("ShortTermBorrowings");
        var network = DebtTestSource.Network().Replace("#us-gaap_ShortTermBorrowings", "#us-gaap_LongTermNotesPayable");

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(network));

        Assert.That(result.Debt, Is.Null);
        Assert.That(result.Reason, Does.StartWith("UnqualifiedDebtScopeOrSign"));
    }
}
