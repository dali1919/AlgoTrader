using AlgoTrader.Fundamental.Features;
using AlgoTrader.Technical.ML;
using NativeFundamental;
using NUnit.Framework;

namespace NativeFundamentalTests;

public sealed class AdapterTests
{
    [Test]
    public void CorporateTransform_FutureExtremeCannotAffectFitAndMissingStaysFlagged()
    {
        var training = new[] { Snapshot(1), Snapshot(2), Snapshot(3) };
        var fitted = CorporateTransform.Fit(training);
        var missing = Snapshot(null);

        var actual = fitted.Apply(missing);
        Assert.That(actual, Has.Length.EqualTo(27));
        Assert.That(actual.Take(9).Where((_, index) => index != 3), Is.All.EqualTo(2));
        Assert.That(actual[3], Is.EqualTo(.5f));
        Assert.That(actual.Skip(9).Take(9).Where((_, index) => index != 3), Is.All.EqualTo(0));
        Assert.That(actual[12], Is.EqualTo(1));
        fitted.Apply(Snapshot(1000000));
        Assert.That(fitted.Apply(missing), Is.EqualTo(actual));
    }

    [Test]
    public void Train_DynamicTechnicalOnly_ReproducesNativeProbabilitiesAfterSerialization()
    {
        var start = DateTimeOffset.Parse("2020-01-01T20:00:00Z");
        var protocol = new TechnicalTrendProtocol("Short", 5, [-.03, -.01, .01, .03]);
        var rows = Enumerable.Range(0, 700).Select(index =>
        {
            var label = index % 5;
            var value = new[] { -.05, -.02, 0, .02, .05 }[label];
            return new TechnicalMlRow("SYNTHETIC", start.AddDays(index), Enumerable.Range(0, 50).Select(column =>
                (float)Math.Sin(index * (column + 1) * .13)).ToArray(), start.AddDays(index + 5), value, value > 0);
        }).ToArray();
        var calibration = start.AddDays(400);
        var test = start.AddDays(600);
        var split = TechnicalMlSplit.Create(rows, calibration, test, start.AddDays(699), start.AddDays(699));
        var native = new TechnicalTrendTrainer().Train(split, protocol, TechnicalMlAlgorithm.LightGbm, "synthetic-only");
        AugmentedRow Convert(TechnicalMlRow row) => new(row.Symbol, row.AsOf, row.LabelEndAt!.Value, protocol.Classify(row.ForwardReturn!.Value), row.Features, "synthetic");
        var adapter = LightGbmAdapter.Train(split.Train.Select(Convert).ToArray(), split.Calibration.Select(Convert).ToArray(),
            calibration, test, "Technical", TechnicalMlDataset.FeatureNames.ToArray());
        adapter = ResearchJson.Decode<AugmentedModel>(ResearchJson.Encode(adapter));

        var expected = new TechnicalTrendPredictor().PredictMany(native, split.Test);
        var actual = LightGbmAdapter.Predict(adapter, split.Test.Select(Convert).ToArray());
        Assert.That(actual.SelectMany((values, index) => values.Select((value, label) => Math.Abs(value - expected[index][label]))).Max(), Is.LessThan(1e-12));
        Assert.That(adapter.Id, Is.EqualTo(AugmentedModel.ComputeId(adapter)));
        Assert.Throws<ArgumentException>(() => LightGbmAdapter.Train(split.Calibration.Select(Convert).ToArray(), split.Train.Select(Convert).ToArray(),
            calibration, test, "Wrong", TechnicalMlDataset.FeatureNames.ToArray()));
        Assert.Throws<ArgumentException>(() => LightGbmAdapter.Predict(adapter with { InverseTemperature = 999 }, split.Test.Select(Convert).ToArray()));
    }

    [Test]
    public void Snapshot_FutureFilingCannotChangeEarlierJoinAndStaleValuesRemainMissing()
    {
        var at = DateTimeOffset.Parse("2025-01-02T21:00:00Z");
        var fact = new FundamentalFactVersion("issuer", "Revenue", "USD", new(2023, 1, 1), new(2023, 12, 31), 100,
            at.AddYears(-1), at.AddYears(1), "old", "hash");
        var original = CorporateSnapshots.Build("A", "issuer", [at], [fact]).Single();
        var future = fact with { Value = 1000000, AvailableFrom = at.AddDays(1), Version = "future" };
        var repeated = CorporateSnapshots.Build("A", "issuer", [at], [fact, future]).Single();

        Assert.That(repeated.Id, Is.EqualTo(original.Id));
        Assert.That(repeated.Values, Is.All.Null);
        Assert.That(repeated.KnowledgeMode, Is.EqualTo(FundamentalKnowledgeMode.HistoricalReconstruction));
    }

    [Test]
    public void CorporateTransform_UnprovenOrMissingDebt_RejectsBeforeImputation()
    {
        var unqualified = Snapshot(1) with { Dependencies = [] };
        unqualified = unqualified with { Id = FundamentalFeatureSnapshot.ComputeId(unqualified) };
        var fitted = new CorporateTransform(new double[9], new double[9], new double[9], new int[9]);

        Assert.Throws<ArgumentException>(() => CorporateTransform.Fit([unqualified]));
        Assert.Throws<ArgumentException>(() => fitted.Apply(unqualified));
    }

    private static FundamentalFeatureSnapshot Snapshot(double? value)
    {
        var at = DateTimeOffset.Parse("2025-01-02T21:00:00Z");
        var values = Enumerable.Repeat(value, 9).ToArray();
        values[3] = .5;
        var debt = new FundamentalFactVersion("issuer", "Debt", "USD", null, new(2024, 12, 31), 50,
            at.AddDays(-1), at.AddDays(-1), "filing", "proof");
        var dependencies = new[] { debt, debt with { Concept = "Assets", Value = 100 },
            debt with { Concept = FundamentalFeatureSnapshot.DebtQualificationConcept, Unit = "binary", Value = 1 } };
        var snapshot = new FundamentalFeatureSnapshot(string.Empty, "A", DateTimeOffset.Parse("2025-01-02T21:00:00Z"), "Corporate-Compact-v1",
            CorporateSnapshots.Names, values, Enumerable.Repeat(90d, 9).ToArray(), FundamentalKnowledgeMode.HistoricalReconstruction, dependencies);
        return snapshot with { Id = FundamentalFeatureSnapshot.ComputeId(snapshot) };
    }
}
