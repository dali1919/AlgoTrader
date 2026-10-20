using AlgoTrader.Technical.ML;
using NUnit.Framework;

namespace AlgoTrader.Technical.ML.Tests;

public sealed class TechnicalMlTests
{
    [Test]
    public void Build_NextOpenEntryAndCosts_Uses63SessionExposure()
    {
        var bars = Bars(300);
        var entry = 220;
        bars[entry] = bars[entry] with { Open = 100, High = 201, Low = 99 };
        bars[entry + 62] = bars[entry + 62] with { Close = 106, High = 201, Low = 99 };
        var protocol = new TechnicalMlProtocol(RoundTripCostBps: 100);

        var row = TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", bars), protocol)
            .Single(value => value.AsOf == bars[entry - 1].AvailableAt);

        Assert.That(row.ForwardReturn, Is.EqualTo(0.0494).Within(1e-9));
        Assert.That(row.Label, Is.False);
        Assert.That(row.LabelEndAt, Is.EqualTo(bars[entry + 62].AvailableAt));
    }

    [Test]
    public void Build_FuturePerturbation_DoesNotChangeHistoricalFeatures()
    {
        var bars = Bars(400);
        var original = TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", bars), new());
        var changed = bars.Select((bar, i) => i > 250 ? bar with
        {
            Open = bar.Open * 3, High = bar.High * 3, Low = bar.Low * 3, Close = bar.Close * 3
        } : bar).ToArray();

        var revised = TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", changed), new());

        Assert.That(revised.Where(row => row.AsOf <= bars[250].AvailableAt).Select(row => row.Features),
            Is.EqualTo(original.Where(row => row.AsOf <= bars[250].AvailableAt).Select(row => row.Features)));
    }

    [Test]
    public void Split_OverlappingOutcomes_PurgesEveryAssetByTimestamp()
    {
        var rows = Enumerable.Range(0, 400).SelectMany(i => new[] { "A", "B" }.Select(symbol =>
            new TechnicalMlRow(symbol, At(i), Enumerable.Repeat(0f, TechnicalMlDataset.FeatureCount).ToArray(),
                At(i + 63), 0.1, true))).ToArray();

        var split = TechnicalMlSplit.Create(rows, At(200), At(300), At(350), At(400));

        Assert.That(split.Train.All(row => row.LabelEndAt < At(200)), Is.True);
        Assert.That(split.Calibration.All(row => row.AsOf >= At(200) && row.LabelEndAt < At(300)), Is.True);
        Assert.That(split.Test.All(row => row.AsOf >= At(300) && row.AsOf < At(350) && row.LabelEndAt <= At(400)), Is.True);
    }

    [Test]
    public void Build_UnmaturedTail_PreservesNullLabels()
    {
        var rows = TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", Bars(300)), new());

        Assert.That(rows.TakeLast(63).All(row => row.Label is null && row.LabelEndAt is null), Is.True);
        Assert.That(rows[0].Features.All(float.IsFinite), Is.True);
    }

    [Test]
    public void Build_InvalidPriceConvention_RejectsAmbiguousAdjustments()
    {
        Assert.Throws<ArgumentException>(() => TechnicalMlDataset.Build(new("A", "AdjustedCloseMixedRawOHLC", Bars(300)), new()));
    }

    [TestCase(TechnicalMlAlgorithm.LogisticRegression)]
    [TestCase(TechnicalMlAlgorithm.LightGbm)]
    public void Train_SaveLoad_PreservesCalibratedProbabilities(TechnicalMlAlgorithm algorithm)
    {
        var rows = Enumerable.Range(0, 600).Select(i => new TechnicalMlRow("A", At(i),
            Enumerable.Repeat((float)Math.Sin(i * 0.31), TechnicalMlDataset.FeatureCount).ToArray(),
            At(i + 63), Math.Sin(i * 0.31) * 0.2, Math.Sin(i * 0.31) > 0.25)).ToArray();
        var split = TechnicalMlSplit.Create(rows, At(300), At(450), At(500), At(600));

        var model = new TechnicalMlTrainer().Train(split, new(), algorithm, "fixture-v1");
        var json = System.Text.Json.JsonSerializer.Serialize(model);
        var restored = System.Text.Json.JsonSerializer.Deserialize<TechnicalMlModel>(json)!;
        var service = new TechnicalMlPredictor();
        Assert.Throws<ArgumentException>(() => service.Predict(restored, rows[100]));
        Assert.Throws<ArgumentException>(() => service.Predict(restored with { CalibrationSlope = 999 }, rows[499]));
        var probability = service.Predict(restored, rows[499]);

        Assert.That(probability, Is.InRange(0.0, 1.0));
        Assert.That(probability, Is.EqualTo(service.Predict(model, rows[499])).Within(1e-10));
        Assert.That(model.TrainingKnowledgeThrough, Is.LessThan(At(300)));
        Assert.That(model.CalibrationKnowledgeThrough, Is.LessThan(At(450)));
        Assert.That(model.PredictiveValidation, Is.EqualTo("NotEstablished"));
    }

    [Test]
    public void Train_OneClass_RejectsUnidentifiableExperiment()
    {
        var rows = Enumerable.Range(0, 600).Select(i => new TechnicalMlRow("A", At(i),
            new float[TechnicalMlDataset.FeatureCount], At(i + 63), 0.1, true)).ToArray();
        var split = TechnicalMlSplit.Create(rows, At(300), At(450), At(500), At(600));

        Assert.Throws<ArgumentException>(() => new TechnicalMlTrainer().Train(split, new(), TechnicalMlAlgorithm.LogisticRegression, "fixture"));
    }

    [Test]
    public void Wilder_Seed_Uses14ActualVariationsAndExcludesArtificialZero()
    {
        var values = new[] { 999.0 }.Concat(Enumerable.Range(1, 15).Select(value => (double)value)).ToArray();

        var smoothed = TechnicalMlDataset.Wilder(values, 14, 1);

        Assert.That(smoothed[13], Is.Zero);
        Assert.That(smoothed[14], Is.EqualTo(7.5).Within(1e-12));
        Assert.That(smoothed[15], Is.EqualTo((13 * 7.5 + 15) / 14).Within(1e-12));
        Assert.That(TechnicalMlDataset.Ema(values.Skip(1).ToArray(), 3)[2], Is.EqualTo(2));
    }

    [Test]
    public void Build_MonotoneBars_ProducesReferenceRsiAdxAndAtr()
    {
        var bars = Enumerable.Range(0, 300).Select(i => new TechnicalMlBar(DateOnly.FromDateTime(At(i).Date),
            At(i), 100 + i, 102 + i, 98 + i, 100 + i)).ToArray();

        var row = TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", bars), new())[0];

        Assert.That(row.Features[4], Is.EqualTo(1));
        Assert.That(row.Features[7], Is.EqualTo(4.0 / 319).Within(1e-8));
        Assert.That(row.Features[8], Is.EqualTo(1));
    }

    [Test]
    public void Build_BadChronologyAndProtocol_RejectsInvalidInputs()
    {
        var bars = Bars(300);
        bars[250] = bars[250] with { AvailableAt = At(249) };

        Assert.Throws<ArgumentException>(() => TechnicalMlDataset.Build(new("A", "SplitAdjustedOHLCNoDividends", bars), new()));
        Assert.Throws<ArgumentException>(() => new TechnicalMlProtocol(HorizonSessions: 0).Validate());
        Assert.Throws<ArgumentException>(() => new TechnicalMlProtocol(RoundTripCostBps: double.NaN).Validate());
        Assert.Throws<ArgumentException>(() => TechnicalMlSplit.Create([], At(10), At(9), At(20), At(30)));
    }

    [Test]
    public async Task RunAsync_QualifiedSyntheticOhlc_ArchivesBothModelsAndOutOfSampleReports()
    {
        var folder = Path.Combine(Path.GetTempPath(), "technical-ml-" + Guid.NewGuid().ToString("N"));
        var bars = Enumerable.Range(0, 1400).Select(i =>
        {
            var price = 100 * Math.Exp(0.0001 * i + 0.25 * Math.Sin(i * 0.04));
            return new TechnicalMlBar(DateOnly.FromDateTime(At(i).Date), At(i), price, price * 1.01, price * 0.99, price);
        }).ToArray();
        var request = new TechnicalMlCampaignRequest("synthetic-ohlc-v1",
            [new("A", "SplitAdjustedOHLCNoDividends", bars)], new(),
            [new("fold-1", At(700), At(1000), At(1100))], At(1300));
        try
        {
            await TechnicalMlCampaign.RunAsync(request, folder);

            var files = Directory.GetFiles(folder, "*.model.json");
            Assert.That(files, Has.Length.EqualTo(2));
            using var report = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "report.json")));
            Assert.That(report.RootElement.GetProperty("PredictiveValidation").GetString(), Is.EqualTo("NotEstablished"));
            foreach (var result in report.RootElement.GetProperty("Results").EnumerateArray())
            {
                Assert.That(result.GetProperty("Count").GetInt32(), Is.EqualTo(100));
                Assert.That(result.GetProperty("Brier").GetDouble(), Is.InRange(0.0, 1.0));
                Assert.That(result.GetProperty("CalibrationBins").EnumerateArray().Sum(bin => bin.GetProperty("Count").GetInt32()), Is.EqualTo(100));
                Assert.That(result.GetProperty("FoldId").GetString(), Is.EqualTo("fold-1"));
            }
            Assert.ThrowsAsync<ArgumentException>(() => TechnicalMlCampaign.RunAsync(request, folder));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    private static TechnicalMlBar[] Bars(int count) => Enumerable.Range(0, count).Select(i =>
        new TechnicalMlBar(DateOnly.FromDateTime(At(i).Date), At(i), 200 + Math.Sin(i * 0.17),
            202 + Math.Sin(i * 0.17), 198 + Math.Sin(i * 0.17), 200 + Math.Sin(i * 0.17))).ToArray();

    private static DateTimeOffset At(int day) => new DateTimeOffset(2020, 1, 1, 22, 0, 0, TimeSpan.Zero).AddDays(day);
}
