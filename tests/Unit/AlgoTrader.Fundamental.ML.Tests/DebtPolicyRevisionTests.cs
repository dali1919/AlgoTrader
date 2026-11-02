using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class DebtPolicyRevisionTests
{
    private static FundamentalFeatureSnapshot QualifiedSnapshot()
    {
        var facts = FundamentalSourceParser.ParseSec(DebtTestSource.Json(), DebtTestSource.Cik,
            DebtTestSource.Observed, "company-hash", debtCalculationSources: [DebtTestSource.Capture()]);
        var assets = facts.Single(fact => fact.Concept == "Assets");
        facts = facts.Append(assets with
        {
            Concept = "Revenue", PeriodStart = new DateOnly(2023, 1, 1), Value = 1000
        }).ToArray();
        var decision = facts.Max(fact => fact.AvailableFrom).AddDays(10);
        return new CorporateFeatureBuilder().Build("A", DebtTestSource.Cik, decision, facts,
            FundamentalKnowledgeMode.HistoricalReconstruction);
    }

    [Test]
    public void ParseSec_CurrentAccountingRevision_EmitsVersionedMarker()
    {
        var snapshot = QualifiedSnapshot();

        Assert.That(snapshot.Dependencies.Any(fact => fact.Concept == "DebtQualificationV2"), Is.True);
        Assert.That(snapshot.Dependencies.Any(fact => fact.Concept == "DebtQualification"), Is.False);
    }

    [Test]
    public void Build_LegacyAccountingMarker_CannotReusePriorAdmission()
    {
        var snapshot = QualifiedSnapshot();
        var legacy = snapshot.Dependencies.Select(fact => fact.Concept == "DebtQualificationV2"
            ? fact with { Concept = "DebtQualification" } : fact).ToArray();

        var result = new CorporateFeatureBuilder().Build("A", DebtTestSource.Cik, snapshot.DecisionAt,
            legacy, FundamentalKnowledgeMode.HistoricalReconstruction);

        Assert.That(result.Values[3], Is.Null);
    }

    [Test]
    public void HasQualifiedDebt_ResealedLegacySnapshot_RejectsPreviousAccountingRevision()
    {
        var snapshot = QualifiedSnapshot();
        Assert.That(snapshot.Values[3], Is.Not.Null);
        var legacy = snapshot with
        {
            Dependencies = snapshot.Dependencies.Select(fact => fact.Concept == "DebtQualificationV2"
                ? fact with { Concept = "DebtQualification" } : fact).ToArray()
        };
        legacy = legacy with { Id = FundamentalFeatureSnapshot.ComputeId(legacy) };

        Assert.That(legacy.HasQualifiedDebt(), Is.False);
    }
}
