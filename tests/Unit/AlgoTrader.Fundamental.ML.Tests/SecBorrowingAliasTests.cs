using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecBorrowingAliasTests
{
    [TestCase("ShortTermBankLoansAndNotesPayable")]
    [TestCase("OtherShortTermBorrowings")]
    [TestCase("NotesPayableRelatedPartiesClassifiedCurrent")]
    public void Resolve_ReportedCurrentBorrowingConcept_QualifiesDisjointBalanceSheet(string concept)
    {
        var amounts = DebtTestSource.Amounts();
        amounts[concept] = amounts["ShortTermBorrowings"];
        amounts.Remove("ShortTermBorrowings");
        var network = DebtTestSource.Network().Replace("#us-gaap_ShortTermBorrowings", "#us-gaap_" + concept);

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(network));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Components, Does.Contain("us-gaap_" + concept));
    }

    [Test]
    public void Resolve_ReportedNoncurrentRelatedPartyNote_QualifiesWithoutAddingItsCurrentPortion()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["NotesPayableRelatedPartiesNoncurrent"] = amounts["LongTermDebtNoncurrent"];
        amounts.Remove("LongTermDebtNoncurrent");
        var network = DebtTestSource.Network().Replace("#us-gaap_LongTermDebtNoncurrent", "#us-gaap_NotesPayableRelatedPartiesNoncurrent");

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(network));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Components, Does.Not.Contain("us-gaap_LongTermDebtCurrent"));
    }
}
