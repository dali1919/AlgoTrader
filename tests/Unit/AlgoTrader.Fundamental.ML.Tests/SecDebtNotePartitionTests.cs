using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class SecDebtNotePartitionTests
{
    private static Dictionary<string, decimal> Amounts()
    {
        var amounts = DebtTestSource.Amounts();
        amounts["DebtCurrent"] = 100;
        amounts["OtherShortTermBorrowings"] = 40;
        return amounts;
    }

    private static string Balance() => DebtTestSource.Network(DebtTestSource.Edges()
        .Select(edge => (edge.Parent, edge.Child == "ShortTermBorrowings" ? "DebtCurrent" : edge.Child, edge.Weight)).ToArray());

    private static string Note(string second = "OtherShortTermBorrowings", decimal weight = 1) => DebtTestSource.Network(
        [("DebtCurrent", "LongTermDebtCurrent", 1), ("DebtCurrent", second, weight)], "https://issuer.example/DebtNote");

    [Test]
    public void Resolve_SameContextReconciledNotePartition_UsesChildrenOnce()
    {
        var amounts = Amounts();
        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts),
            DebtTestSource.Capture(DebtTestSource.Combine(Balance(), Note()), DebtTestSource.Instance(amounts)));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Components, Is.EquivalentTo(new[] { "us-gaap_LongTermDebtCurrent", "us-gaap_OtherShortTermBorrowings", "us-gaap_LongTermDebtNoncurrent" }));
        Assert.That(result.Reason, Does.Contain("SupplementalDebtCalculation"));
    }

    [TestCase("missing")]
    [TestCase("dimension")]
    [TestCase("unreconciled")]
    [TestCase("negative")]
    [TestCase("custom")]
    [TestCase("other-arcrole")]
    [TestCase("conflicting-note")]
    [TestCase("companyfacts-only")]
    [TestCase("overlap")]
    [TestCase("nested")]
    [TestCase("single-child")]
    [TestCase("missing-parent")]
    [TestCase("conflicting-child")]
    public void Resolve_UnprovenNotePartition_RemainsQuarantined(string scenario)
    {
        var amounts = Amounts();
        var note = Note();
        if (scenario == "missing")
        {
            amounts.Remove("OtherShortTermBorrowings");
        }
        if (scenario == "unreconciled")
        {
            amounts["OtherShortTermBorrowings"] = 39;
        }
        if (scenario == "negative")
        {
            note = Note(weight: -1);
        }
        if (scenario == "custom")
        {
            note = note.Replace("us-gaap_OtherShortTermBorrowings", "issuer_OtherShortTermBorrowings");
        }
        if (scenario == "other-arcrole")
        {
            note = note.Replace("http://www.xbrl.org/2003/arcrole/summation-item", "https://xbrl.org/2023/arcrole/summation-item");
        }
        if (scenario == "single-child")
        {
            note = DebtTestSource.Network([("DebtCurrent", "ShortTermBorrowings", 1)], "https://issuer.example/DebtNote");
        }
        if (scenario == "missing-parent")
        {
            amounts.Remove("DebtCurrent");
        }
        var network = DebtTestSource.Combine(Balance(), note);
        if (scenario == "conflicting-note")
        {
            network = DebtTestSource.Combine(network, Note("ShortTermBorrowings").Replace("/DebtNote", "/DifferentNote"));
        }
        if (scenario == "nested")
        {
            network = DebtTestSource.Combine(network, DebtTestSource.Network([("LongTermDebtCurrent", "ShortTermBorrowings", 1)], "https://issuer.example/DebtNote"));
        }
        if (scenario == "overlap")
        {
            amounts["OtherLiabilitiesCurrent"] = 340;
            network = DebtTestSource.Combine(network, DebtTestSource.Network([("LiabilitiesCurrent", "LongTermDebtCurrent", 1)]));
        }
        string? instance = DebtTestSource.Instance(amounts);
        if (scenario == "dimension")
        {
            instance = instance.Replace("<g:OtherShortTermBorrowings contextRef='c'", "<g:OtherShortTermBorrowings contextRef='dim'");
        }
        if (scenario == "conflicting-child")
        {
            instance = DebtTestSource.Instance(amounts, extra: "<g:OtherShortTermBorrowings contextRef='c' unitRef='usd' decimals='INF'>41</g:OtherShortTermBorrowings>");
        }
        if (scenario == "companyfacts-only")
        {
            instance = null;
        }

        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(network, instance));

        Assert.That(result.Debt, Is.Null);
    }

    [Test]
    public void Resolve_IdenticalEffectiveNotePartitions_RecordsBothRoles()
    {
        var amounts = Amounts();
        var network = DebtTestSource.Combine(Balance(), Note(), Note().Replace("/DebtNote", "/SamePartition"));
        var result = DebtTestSource.Resolve(DebtTestSource.Json(amounts), DebtTestSource.Capture(network, DebtTestSource.Instance(amounts)));

        Assert.That(result.Debt, Is.EqualTo(1000));
        Assert.That(result.Reason, Does.Contain("/DebtNote").And.Contain("/SamePartition"));
    }
}
