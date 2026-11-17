using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.ML;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

public sealed class NonDebtProfileTests
{
    private static readonly DateTimeOffset Decision = DateTimeOffset.Parse("2022-03-01T21:00:00Z");

    private static FundamentalFactVersion[] Facts()
    {
        var facts = new List<FundamentalFactVersion>();
        foreach (var year in new[] { 2020, 2021 })
        {
            foreach (var item in new[] { ("Revenue", year == 2020 ? 100d : 120d), ("OperatingIncome", 20d),
                ("NetIncome", 10d), ("OperatingCashFlow", 30d), ("Assets", 200d) })
            {
                facts.Add(new("issuer", item.Item1, "USD", item.Item1 == "Assets" ? null : new DateOnly(year, 1, 1),
                    new(year, 12, 31), item.Item2, Decision.AddDays(-20), Decision.AddDays(-10), year.ToString(), "source"));
            }
        }
        return facts.ToArray();
    }

    private static FundamentalFeatureSnapshot Eight() => new CorporateFeatureBuilder().Build("A", "issuer", Decision,
        Facts(), FundamentalKnowledgeMode.HistoricalReconstruction, 180, CorporateFeatureProfiles.Eight);

    [Test]
    public void Build_EightWithoutDebt_PreservesNonDebtValuesAndIndependentIdentity()
    {
        var nine = new CorporateFeatureBuilder().Build("A", "issuer", Decision, Facts(), FundamentalKnowledgeMode.HistoricalReconstruction);
        var eight = Eight();
        Assert.That(nine.Profile, Is.EqualTo(CorporateFeatureProfiles.Nine));
        Assert.That(nine.Values[3], Is.Null);
        Assert.That(nine.HasQualifiedDebt(), Is.False);
        Assert.That(eight.Profile, Is.EqualTo(CorporateFeatureProfiles.Eight));
        Assert.That(eight.FeatureNames, Does.Not.Contain("DebtToAssets"));
        Assert.That(eight.Values, Is.EqualTo(nine.Values.Where((_, index) => index != 3)));
        Assert.That(eight.Id, Is.Not.EqualTo(nine.Id));
        Assert.That(eight.Dependencies.Any(fact => fact.Concept is "Debt" or FundamentalFeatureSnapshot.DebtQualificationConcept), Is.False);
        Assert.DoesNotThrow(eight.Validate);
    }

    [Test]
    public void Build_UnknownProfile_RejectsInsteadOfFallingBack()
    {
        Assert.Throws<ArgumentException>(() => new CorporateFeatureBuilder().Build("A", "issuer", Decision,
            Facts(), FundamentalKnowledgeMode.HistoricalReconstruction, 180, "Unknown"));
        Assert.Throws<ArgumentException>(() => CorporateFeatureProfiles.ProjectEight(Eight()));
    }

    [Test]
    public void FitAndTransform_EightMissingValue_RejectsBeforeMedianImputation()
    {
        var complete = Eight();
        var values = complete.Values.ToArray();
        values[2] = null;
        var missing = complete with { Values = values };
        missing = missing with { Id = FundamentalFeatureSnapshot.ComputeId(missing) };
        Assert.Throws<ArgumentException>(() => FundamentalPreprocessor.Fit([complete, complete, complete, complete, missing]));
        var preprocessing = FundamentalPreprocessor.Fit([complete]);
        Assert.Throws<ArgumentException>(() => preprocessing.Transform(missing));
        Assert.That(preprocessing.Transform(complete), Has.Length.EqualTo(24));
    }

    [Test]
    public void Fit_MixedCanonicalProfiles_RejectsIncompatibleSchema()
    {
        var nine = new CorporateFeatureBuilder().Build("A", "issuer", Decision, Facts(), FundamentalKnowledgeMode.HistoricalReconstruction);
        Assert.Throws<ArgumentException>(() => FundamentalPreprocessor.Fit([Eight(), nine]));
    }

    [Test]
    public void Build_FutureRevisionOrExpiredPeriod_DoesNotManufactureEightValues()
    {
        var original = Eight();
        var future = Facts()[0] with { Value = 999, AvailableFrom = Decision.AddDays(1), Version = "future" };
        var result = new CorporateFeatureBuilder().Build("A", "issuer", Decision, Facts().Append(future).ToArray(),
            FundamentalKnowledgeMode.HistoricalReconstruction, 180, CorporateFeatureProfiles.Eight);
        Assert.That(result.Id, Is.EqualTo(original.Id));
        var expired = new CorporateFeatureBuilder().Build("A", "issuer", Decision.AddYears(2), Facts(),
            FundamentalKnowledgeMode.HistoricalReconstruction, 180, CorporateFeatureProfiles.Eight);
        Assert.That(expired.Values, Is.All.Null);
    }
}
