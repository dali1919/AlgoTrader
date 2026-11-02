using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.ML;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class DebtAdmissionTests
{
    private static FundamentalFeatureSnapshot Snapshot()
    {
        var at = DateTimeOffset.Parse("2024-06-01T00:00:00Z");
        var debt = new FundamentalFactVersion("issuer", "Debt", "USD", null, new(2023, 12, 31), 50,
            at.AddDays(-1), at.AddDays(-1), "filing", "evidence-hash");
        var snapshot = new FundamentalFeatureSnapshot(string.Empty, "SYNTHETIC", at, "Corporate-Compact-v2",
            ["DebtToAssets"], [.25], [1], FundamentalKnowledgeMode.StrictObservedAsOf,
            [debt, debt with { Concept = "Assets", Value = 200 }, debt with { Concept = FundamentalFeatureSnapshot.DebtQualificationConcept, Unit = "binary", Value = 1 }]);
        return Rehash(snapshot);
    }

    private static FundamentalFeatureSnapshot Rehash(FundamentalFeatureSnapshot snapshot)
        => snapshot with { Id = FundamentalFeatureSnapshot.ComputeId(snapshot) };

    [Test]
    public void HasQualifiedDebt_MatchingSourcePeriodAndValue_AcceptsAndPreprocesses()
    {
        var snapshot = Snapshot();

        Assert.That(snapshot.HasQualifiedDebt(), Is.True);
        Assert.That(FundamentalPreprocessor.Fit([snapshot]).Transform(snapshot), Has.Length.EqualTo(3));
    }

    [TestCase("missing")]
    [TestCase("marker")]
    [TestCase("hash")]
    [TestCase("period")]
    [TestCase("version")]
    [TestCase("assets")]
    [TestCase("ratio")]
    [TestCase("negative")]
    [TestCase("duration")]
    public void HasQualifiedDebt_UnprovenDebt_IsRejectedBeforeFitAndInference(string kind)
    {
        var original = Snapshot();
        var facts = original.Dependencies.ToArray();
        switch (kind)
        {
            case "marker": facts[2] = facts[2] with { Value = 0 }; break;
            case "hash": facts[2] = facts[2] with { SourceHash = "other" }; break;
            case "period": facts[2] = facts[2] with { PeriodEnd = new(2022, 12, 31) }; break;
            case "version": facts[2] = facts[2] with { Version = "other" }; break;
            case "assets": facts[1] = facts[1] with { Value = 0 }; break;
            case "duration": facts[2] = facts[2] with { PeriodStart = new(2023, 1, 1) }; break;
            case "negative": facts[0] = facts[0] with { Value = -50 }; break;
        }
        var snapshot = Rehash(original with { Dependencies = facts, Values = [kind == "missing" ? null : kind == "ratio" ? .5 : .25] });
        var transform = FundamentalPreprocessor.Fit([original]);

        Assert.That(snapshot.HasQualifiedDebt(), Is.False);
        Assert.Throws<ArgumentException>(() => FundamentalPreprocessor.Fit([snapshot]));
        Assert.Throws<ArgumentException>(() => transform.Transform(snapshot));
    }

    [Test]
    public void Build_AssetsAndQualifiedDebtFromDifferentFilings_LeavesDebtRatioMissing()
    {
        var original = Snapshot();
        var facts = original.Dependencies.Select(fact => fact.Concept == "Assets" ? fact with { Version = "another-filing" } : fact).ToList();
        facts.Add(facts[0] with { Concept = "Revenue", Value = 100, PeriodStart = new(2023, 1, 1) });

        var snapshot = new CorporateFeatureBuilder().Build("SYNTHETIC", "issuer", original.DecisionAt,
            facts.ToArray(), FundamentalKnowledgeMode.StrictObservedAsOf);

        Assert.That(snapshot.Values[3], Is.Null);
    }

    [Test]
    public void HasQualifiedDebt_NonDebtSchema_DoesNotRequireUnselectedDebt()
    {
        var snapshot = Rehash(Snapshot() with { FeatureNames = ["NetMargin"], Dependencies = [] });

        Assert.That(snapshot.HasQualifiedDebt(), Is.True);
    }

    [Test]
    public void HasQualifiedDebt_TamperedSnapshot_RejectsBeforeProofCheck()
    {
        Assert.Throws<ArgumentException>(() => (Snapshot() with { Values = [.5] }).HasQualifiedDebt());
    }
}
