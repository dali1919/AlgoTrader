using AlgoTrader.Fundamental.Sources;
using NativeFundamental;
using NUnit.Framework;

namespace ScopeStudy.Tests;

public sealed class PointReturnModelTests
{
    private static PreparedRow Row(int index)
    {
        var asOf = DateTimeOffset.Parse("2020-01-01T21:00:00Z").AddDays(index);
        var features = new float[50];
        features[0] = index - 50;
        var target = (index - 50) * .001;
        return new("A", "A-0", asOf, features, new double[9], "Corporate-Compact-v2", "snapshot", "source",
            asOf.AddDays(64), target, .1 + target, .1, SecDebtResolver.Policy, new string('a', 64));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Train_ContinuousSignedReturns_ReplaysUnboundedPointScores(bool eightFactor)
    {
        PreparedRow SelectedRow(int index) => eightFactor
            ? Row(index) with { FundamentalProfile = "Corporate-NonDebt-P8-v1", Fundamental = new double[8],
                DebtQualificationPolicy = null, DebtQualificationSha256 = null } : Row(index);
        var model = PointReturnAdapter.Train(Enumerable.Range(0, 100).Select(SelectedRow).ToArray(), DateTimeOffset.Parse("2021-01-01T00:00:00Z"));
        Assert.That(model.TargetId, Is.EqualTo(StudyTarget.Resolve("MediumRelativeSPY").ReturnProtocol.TargetId));
        var test = new[] { SelectedRow(0) with { AsOf = DateTimeOffset.Parse("2021-01-02T21:00:00Z"), LabelEndAt = null, ForwardReturn = null, AssetNetReturn = null, BenchmarkReturn = null },
            SelectedRow(99) with { AsOf = DateTimeOffset.Parse("2021-01-03T21:00:00Z"), LabelEndAt = null, ForwardReturn = null, AssetNetReturn = null, BenchmarkReturn = null } };

        var first = PointReturnAdapter.Predict(model, test);
        var restored = ResearchJson.Decode<PointReturnModel>(ResearchJson.Encode(model));

        Assert.That(first[0], Is.LessThan(0));
        Assert.That(first[1], Is.GreaterThan(0));
        Assert.That(PointReturnAdapter.Predict(restored, test), Is.EqualTo(first));
    }

    [Test]
    public void Predict_IntactModelWithWrongTarget_RejectsSemanticMixing()
    {
        var model = PointReturnAdapter.Train(Enumerable.Range(0, 100).Select(Row).ToArray(), DateTimeOffset.Parse("2021-01-01T00:00:00Z"));
        var other = model with { TargetId = StudyTarget.Resolve("Medium").TargetId };
        other = other with { Id = PointReturnModel.ComputeId(other) };

        Assert.Throws<ArgumentException>(() => PointReturnAdapter.Predict(other, [Row(400)]));
    }
}
