using AlgoTrader.Fundamental.Sources;
using NUnit.Framework;

namespace ScopeStudy.Tests;

public sealed class TransformTests
{
    private static PreparedRow Row(int index) => new("A", "segment", DateTimeOffset.Parse("2020-01-01T21:00:00Z").AddDays(index),
        new float[50], Enumerable.Repeat((double)index, 9).ToArray(), "Corporate-Compact-v2", "snapshot", "source",
        DateTimeOffset.Parse("2022-01-01T21:00:00Z"), .1, DebtQualificationPolicy: SecDebtResolver.Policy, DebtQualificationSha256: new string('a', 64));

    [Test]
    public void Fit_OnlyTrainingRows_ClipsLaterExtremeWithoutChangingBounds()
    {
        var transform = CompleteCorporateTransform.Fit(Enumerable.Range(1, 100).Select(Row).ToArray());

        Assert.That(transform.Lower, Is.All.EqualTo(1));
        Assert.That(transform.Upper, Is.All.EqualTo(99));
        Assert.That(transform.Apply(Enumerable.Repeat(1e8, 9).ToArray()), Is.All.EqualTo(99f));
        Assert.That(transform.Upper, Is.All.EqualTo(99));
    }

    [Test]
    public void Apply_MissingFundamental_RejectsInsteadOfImputing()
    {
        var transform = CompleteCorporateTransform.Fit(Enumerable.Range(1, 100).Select(Row).ToArray());

        Assert.Throws<ArgumentException>(() => transform.Apply([1, 2, double.NaN, 4, 5, 6, 7, 8, 9]));
    }
}
