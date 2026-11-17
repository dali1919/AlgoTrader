using NUnit.Framework;

namespace ScopeStudy.Tests;

public sealed class NonDebtAdmissionTests
{
    private static PreparedRow Row(int index = 0) => new("A", "A-0", DateTimeOffset.Parse("2020-01-02T21:00:00Z").AddDays(index),
        new float[50], Enumerable.Repeat((double)index, 8).ToArray(), "Corporate-NonDebt-P8-v1", "original-snapshot", "source",
        DateTimeOffset.Parse("2022-01-01T21:00:00Z"), .1);

    [Test]
    public void Validate_CompleteEightWithoutDebtProof_AcceptsDistinctProfile()
    {
        Assert.DoesNotThrow(() => StudyAdmission.Validate([Row()]));
    }

    [Test]
    public void Validate_EightValuesClaimNineFactorProfile_RejectsSemanticRelabel()
    {
        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row() with { FundamentalProfile = "Corporate-Compact-v2" }]));
    }

    [Test]
    public void Validate_MixedProfiles_RejectsCohort()
    {
        var legacy = Row(1) with { Fundamental = new double[9], FundamentalProfile = "Corporate-Compact-v2",
            DebtQualificationPolicy = "SEC-BalanceSheet-DisjointDebt-v2", DebtQualificationSha256 = new string('a', 64) };
        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row(), legacy]));
    }

    [Test]
    public void Validate_NonDebtMissingOrVolumeLeak_RejectsWithoutImputation()
    {
        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row() with { Fundamental = [1, 2, 3, 4, 5, 6, 7, double.NaN] }]));
        var technical = new float[50];
        technical[48] = 1;
        Assert.Throws<ArgumentException>(() => StudyAdmission.Validate([Row() with { Technical = technical }]));
    }

    [Test]
    public void Fit_EightCompleteTrainingRows_RetainsEightFrozenBounds()
    {
        var transform = CompleteCorporateTransform.Fit(Enumerable.Range(1, 100).Select(Row).ToArray());
        Assert.That(transform.Lower, Has.Length.EqualTo(8));
        Assert.That(transform.Apply(Enumerable.Repeat(1e8, 8).ToArray()), Is.All.EqualTo(99f));
        Assert.Throws<ArgumentException>(() => transform.Apply(new double[9]));
    }
}
