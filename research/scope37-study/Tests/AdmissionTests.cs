using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace ScopeStudy.Tests;

public sealed class AdmissionTests
{
    private static PreparedRow Row() => new("A", "A-0", DateTimeOffset.Parse("2020-01-02T21:00:00Z"),
        new float[50], new double[9], "Corporate-Compact-v2", "snapshot", "source",
        DateTimeOffset.Parse("2020-04-02T20:00:00Z"), .1, DebtQualificationPolicy: SecDebtResolver.Policy, DebtQualificationSha256: new string('a', 64));

    [Test]
    public void Validate_CompleteV2PriceOnlyRow_AcceptsResearchInput()
    {
        Assert.DoesNotThrow(() => StudyAdmission.Validate([Row()]));
    }

    [Test]
    public void Validate_LegacyCompleteRowsWithoutDebtProof_RejectsBeforeStudy()
    {
        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row() with { DebtQualificationPolicy = null, DebtQualificationSha256 = null }]));
    }

    [Test]
    public void Validate_V1AccountingProfile_RejectsSemanticMixing()
    {
        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row() with { FundamentalProfile = "Corporate-Compact-v1" }]));
    }

    [Test]
    public void Validate_NonfiniteFundamental_RejectsImputationInput()
    {
        var values = new double[9];
        values[2] = double.NaN;

        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row() with { Fundamental = values }]));
    }

    [Test]
    public void Validate_UnqualifiedVolumeEnabled_RejectsFeatureLeak()
    {
        var values = new float[50];
        values[44] = 1;

        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row() with { Technical = values }]));
    }

    [Test]
    public void Validate_DuplicateDecisionOrNonfutureLabel_RejectsInput()
    {
        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row(), Row()]));
        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row() with { LabelEndAt = Row().AsOf }]));
    }

    [Test]
    public void Validate_MissingLineage_RejectsInput()
    {
        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row() with { SourceSha256 = "" }]));
    }
}
