using System.Text.Json;
using AlgoTrader.Technical.ML;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace AlgoTrader.Technical.ML.Tests;

public sealed class TechnicalTrendTests
{
    [Test]
    public void Configuration_CustomClassesHorizonsAndFeatureSelection_RoundTripsAndRejectsInvalidSettings()
    {
        var protocol = new TechnicalTrendProtocol("Weekly", 10, [-.02, .02],
            Classes: ["Down", "Flat", "Up"], Features: ["return5"],
            Training: new(LightGbmIterations: 25), Calibration: new(Enabled: false));
        var restored = JsonSerializer.Deserialize<TechnicalTrendProtocol>(JsonSerializer.Serialize(protocol))!;

        restored.Validate();

        Assert.That(restored.Classify(-.03), Is.Zero);
        Assert.That(restored.Classify(0), Is.EqualTo(1));
        Assert.That(restored.Classify(.03), Is.EqualTo(2));
        Assert.That(restored.TargetId, Is.EqualTo(protocol.TargetId));
        Assert.Throws<ArgumentException>(() => (protocol with { Features = ["unknown"] }).Validate());
        Assert.Throws<ArgumentException>(() => (protocol with { Classes = ["Same", "Same", "Up"] }).Validate());
        Assert.Throws<ArgumentException>(() => (protocol with { Training = new(LightGbmIterations: 0) }).Validate());
        Assert.Throws<ArgumentException>(() => (protocol with { Calibration = new(MinimumInverseTemperature: 2, MaximumInverseTemperature: 1) }).Validate());
        Assert.That((protocol with { BoundaryRule = "LowerInclusive" }).Classify(.02), Is.EqualTo(2));
    }

    [TestCase(TechnicalMlAlgorithm.LightGbm)]
    [TestCase(TechnicalMlAlgorithm.LogisticRegression)]
    public void Train_CustomThreeClassesAndMaskedFeatures_PreservesConfigurationAndExcludedFeatureInvariance(TechnicalMlAlgorithm algorithm)
    {
        var protocol = new TechnicalTrendProtocol("Custom", 10, [-.02, .02], Classes: ["Down", "Flat", "Up"],
            Features: ["return5"], Training: new(LightGbmIterations: 30, LogisticIterations: 50), Calibration: new(Enabled: false));
        var split = Split(protocol);

        var model = new TechnicalTrendTrainer().Train(split with { Train = split.Train.Reverse().ToArray() }, protocol, algorithm, "custom-config");
        var predictor = new TechnicalTrendPredictor();
        var original = predictor.PredictMany(model, [split.Test[0]])[0];
        var changed = split.Test[0].Features.ToArray();
        changed[0] = 999;
        var replay = predictor.PredictMany(model, [split.Test[0] with { Features = changed }])[0];

        Assert.That(original, Has.Length.EqualTo(3));
        Assert.That(replay, Is.EqualTo(original));
        Assert.That(model.CalibrationInverseTemperature, Is.EqualTo(1));
        Assert.That(model.Protocol.TrainingOptions.LightGbmIterations, Is.EqualTo(30));
        Assert.That(model.Protocol.ClassNames, Is.EqualTo(new[] { "Down", "Flat", "Up" }));
        var forecast = new TechnicalTrendAnalysisService(predictor).Analyze(new TechnicalTrendModelSet([protocol], [model]), Series(), At(2300));
        Assert.That(forecast.Horizons.Single().Probabilities.Keys, Is.EqualTo(protocol.Classes));
        protocol.Boundaries[0] = -.5;
        Assert.That(model.Protocol.Boundaries[0], Is.EqualTo(-.02));
        Assert.Throws<ArgumentException>(() => new TechnicalTrendAnalysisService(predictor).Analyze(new TechnicalTrendModelSet([protocol], [model]), Series(), At(2300)));
    }

    [TestCase(-0.16, 0)]
    [TestCase(-0.15, 0)]
    [TestCase(-0.149, 1)]
    [TestCase(-0.05, 1)]
    [TestCase(0, 2)]
    [TestCase(0.05, 2)]
    [TestCase(0.051, 3)]
    [TestCase(0.15, 3)]
    [TestCase(0.151, 4)]
    public void Classify_ExactConfiguredBoundaries_AssignsOneOrderedClass(double value, int expected)
    {
        var protocol = TechnicalTrendProtocol.Defaults()[1];

        var label = protocol.Classify(value);

        Assert.That(label, Is.EqualTo(expected));
    }

    [Test]
    public void Protocol_InvalidBoundariesAndEconomicTarget_RejectsAndBindsIdentity()
    {
        var protocol = TechnicalTrendProtocol.Defaults()[1];

        Assert.Throws<ArgumentException>(() => (protocol with { Boundaries = [-.1, -.1, .1, .2] }).Validate());
        Assert.Throws<ArgumentException>(() => (protocol with { Boundaries = [-.1, 0, .1, double.NaN] }).Validate());
        Assert.Throws<ArgumentException>(() => (protocol with { HorizonSessions = 0 }).Validate());
        Assert.Throws<ArgumentException>(() => (protocol with { TargetKind = "BenchmarkExcessReturn" }).Validate());
        Assert.Throws<ArgumentException>(() => protocol.Classify(double.NaN));
        Assert.That((protocol with { Seed = 88 }).TargetId, Is.EqualTo(protocol.TargetId));
        Assert.That((protocol with { Boundaries = [-.2, -.05, .05, .15] }).TargetId, Is.Not.EqualTo(protocol.TargetId));
        Assert.That((protocol with { HorizonSessions = 5 }).TargetId, Is.Not.EqualTo(protocol.TargetId));
    }

    [TestCase(TechnicalMlAlgorithm.LightGbm)]
    [TestCase(TechnicalMlAlgorithm.LogisticRegression)]
    public void Train_NativeMulticlassAndIndependentCalibration_ReloadsFiveProbabilitiesAndScores(TechnicalMlAlgorithm algorithm)
    {
        var protocol = TechnicalTrendProtocol.Defaults()[1];
        var split = Split(protocol);

        var model = new TechnicalTrendTrainer().Train(split, protocol, algorithm, "synthetic-five-classes");
        var restored = JsonSerializer.Deserialize<TechnicalTrendModel>(JsonSerializer.Serialize(model))!;
        var predictor = new TechnicalTrendPredictor();
        var probabilities = predictor.PredictMany(restored, split.Test);
        var evaluation = TechnicalTrendEvaluation.Evaluate(restored, split.Test, predictor, "fold", At(1400));

        Assert.That(probabilities.All(row => row.Length == 5 && row.All(value => value is >= 0 and <= 1)), Is.True);
        Assert.That(probabilities.All(row => Math.Abs(row.Sum() - 1) < 1e-12), Is.True);
        Assert.That(probabilities[0][0], Is.GreaterThan(probabilities[0][4]));
        Assert.That(evaluation.Rows, Is.EqualTo(50));
        Assert.That(evaluation.BrierScore, Is.LessThan(evaluation.BaselineBrierScore));
        Assert.That(evaluation.ConfusionMatrix.Sum(row => row.Sum()), Is.EqualTo(50));
        Assert.That(evaluation.Classes.All(row => row.Support == 10), Is.True);
        Assert.That(evaluation.LogLoss, Is.GreaterThanOrEqualTo(0));
        Assert.That(model.CalibrationInverseTemperature, Is.InRange(0, 10));
        Assert.Throws<ArgumentException>(() => predictor.PredictMany(restored with { CalibrationInverseTemperature = 99 }, split.Test));
        Assert.Throws<ArgumentException>(() => predictor.PredictMany(restored, [split.Calibration[0]]));
        Assert.Throws<ArgumentException>(() => predictor.PredictMany(restored, [split.Test[0] with { Features = [float.NaN] }]));
        Assert.Throws<ArgumentException>(() => TechnicalTrendEvaluation.Evaluate(restored, [], predictor, "empty", At(1400)));
    }

    [Test]
    public void Train_AbsentClassesOrUnpurgedPartitions_FailsWithoutInventedProbabilities()
    {
        var protocol = TechnicalTrendProtocol.Defaults()[1];
        var split = Split(protocol);
        var trainer = new TechnicalTrendTrainer();

        Assert.Throws<ArgumentException>(() => trainer.Train(split with { Train = split.Train.Where(row => row.ForwardReturn <= .15).ToArray() }, protocol, TechnicalMlAlgorithm.LightGbm, "x"));
        Assert.Throws<ArgumentException>(() => trainer.Train(split with { CalibrationStart = split.Train[0].AsOf }, protocol, TechnicalMlAlgorithm.LightGbm, "x"));
        Assert.Throws<ArgumentException>(() => trainer.Train(split with { Calibration = split.Calibration.Select(row => row with { LabelEndAt = At(1100) }).ToArray() }, protocol, TechnicalMlAlgorithm.LightGbm, "x"));
        Assert.Throws<ArgumentException>(() => trainer.Train(split, protocol, (TechnicalMlAlgorithm)99, "x"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Campaign_ThreeHorizonsWithQualifiedPrices_ArchivesReloadsAndReturnsSameDecision(bool relative)
    {
        var folder = Path.Combine(Path.GetTempPath(), "trend-" + Guid.NewGuid().ToString("N"));
        var series = Series();
        var protocols = TechnicalTrendProtocol.Defaults().Select((protocol, index) => relative
            ? protocol with { TargetKind = "BenchmarkExcessReturn", BenchmarkSymbol = "B", RoundTripCostBps = 20 + index * 10 } : protocol).ToArray();
        var benchmark = series with { Symbol = "B", Bars = series.Bars.Select(bar =>
            bar with { Open = 100, Close = 100, High = 101, Low = 99 }).ToArray() };
        var request = new TechnicalTrendCampaignRequest("synthetic-three-horizons", [series], protocols,
            [new("fold", At(1200), At(2200), At(2250))], At(2800), relative ? benchmark : null,
            EvaluationSeries: [series with { Symbol = "External" }]);
        try
        {
            await TechnicalTrendCampaign.RunAsync(request, folder);
            var models = Directory.GetFiles(folder, "*-LightGbm.model.json").Select(path =>
                JsonSerializer.Deserialize<TechnicalTrendModel>(File.ReadAllText(path))!).ToArray();
            var service = new ServiceCollection().AddTechnicalMachineLearning().BuildServiceProvider()
                .GetRequiredService<TechnicalTrendAnalysisService>();
            var result = service.Analyze(new TechnicalTrendModelSet(protocols, models), series, At(2300));
            var mutated = series with { Bars = series.Bars.Select(bar => bar.AvailableAt > At(2300)
                ? bar with { Open = bar.Open * 2, High = bar.High * 2, Low = bar.Low * 2, Close = bar.Close * 2 } : bar).ToArray() };

            var replay = service.Analyze(new TechnicalTrendModelSet(protocols, models.Reverse().ToArray()), mutated, At(2300));

            Assert.That(models, Has.Length.EqualTo(3));
            Assert.That(result.Horizons.Select(row => row.HorizonSessions), Is.EqualTo(new[] { 5, 63, 252 }));
            Assert.That(result.Horizons.All(row => row.Probabilities.Count == 5 && Math.Abs(row.Probabilities.Values.Sum() - 1) < 1e-12), Is.True);
            Assert.That(JsonSerializer.Serialize(replay), Is.EqualTo(JsonSerializer.Serialize(result)));
            Assert.That(result.PredictiveValidation, Is.EqualTo("NotEstablished"));
            Assert.That(File.Exists(Path.Combine(folder, "report.json")), Is.True);
            var observations = (await File.ReadAllLinesAsync(Path.Combine(folder, "observations.jsonl")))
                .Select(line => JsonSerializer.Deserialize<TechnicalTrendObservation>(line)!).ToArray();
            Assert.That(observations, Has.Length.EqualTo(600));
            Assert.That(observations.Count(row => row.Cohort == "ExternalAsset"), Is.EqualTo(300));
            Assert.That(observations.Where(row => row.Cohort == "ExternalAsset").All(row => row.Symbol == "External"), Is.True);
            Assert.That(observations.All(row => row.AsOf > row.ModelKnowledgeThrough && row.LabelEndAt > row.AsOf), Is.True);
            Assert.That(observations.All(row => Math.Abs(row.Probabilities.Sum() - 1) < 1e-9), Is.True);
            Assert.That(observations.Where(row => row.Cohort == "ExternalAsset").All(row =>
                row.Algorithm == "LogisticRegression"
                || row.ReferenceProbabilities.SequenceEqual(models.Single(model => model.Id == row.ModelId).TrainingFrequencies)), Is.True);
            Assert.That(models.All(model => !model.AssetTrainingFrequencies.ContainsKey("External")), Is.True);
            using var report = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(folder, "report.json")));
            Assert.That(report.RootElement.GetProperty("ExternalResults").GetArrayLength(), Is.EqualTo(6));
            Assert.ThrowsAsync<ArgumentException>(() => TechnicalTrendCampaign.RunAsync(request with { EvaluationSeries = [series] }, folder + "-overlap"));
            Assert.That(result.Horizons.All(row => row.TargetKind == protocols[0].TargetKind), Is.True);
            if (!relative)
            {
                Assert.That(JsonSerializer.Serialize(service.Analyze(models, series, At(2300))), Is.EqualTo(JsonSerializer.Serialize(result)));
            }
            Assert.Throws<ArgumentException>(() => service.Analyze(new TechnicalTrendModelSet(protocols, models.Take(2).ToArray()), series, At(2300)));
            Assert.Throws<ArgumentException>(() => service.Analyze(new TechnicalTrendModelSet(protocols, [models[0], models[0], models[0]]), series, At(2300)));
            Assert.Throws<ArgumentException>(() => service.Analyze(new TechnicalTrendModelSet(protocols, models), series with { Currency = "EUR" }, At(2300)));
            Assert.Throws<ArgumentException>(() => service.Analyze(new TechnicalTrendModelSet(protocols, models), series, At(2300).AddHours(1)));
            Assert.ThrowsAsync<ArgumentException>(() => TechnicalTrendCampaign.RunAsync(request, folder));
            Assert.ThrowsAsync<ArgumentException>(() => TechnicalTrendCampaign.RunAsync(request with { Horizons = [] }, folder + "-invalid"));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    [Test]
    public async Task Campaign_MixedFiveAndThreeClassHorizons_ReturnsCompleteNativeForecastAndRejectsAlteredManifest()
    {
        var folder = Path.Combine(Path.GetTempPath(), "trend-mixed-" + Guid.NewGuid().ToString("N"));
        var protocols = TechnicalTrendProtocol.Defaults();
        protocols[1] = protocols[1] with { Classes = ["Bearish", "Neutral", "Bullish"], Boundaries = [-.05, .05] };
        protocols[2] = protocols[2] with { Classes = ["Bearish", "Neutral", "Bullish"], Boundaries = [-.1, .1] };
        var request = new TechnicalTrendCampaignRequest("synthetic-mixed-horizon-control", [Series()], protocols,
            [new("mixed", At(1200), At(2200), At(2250))], At(2800), Algorithms: [TechnicalMlAlgorithm.LightGbm]);
        try
        {
            await TechnicalTrendCampaign.RunAsync(request, folder);
            var manifest = JsonSerializer.Deserialize<TechnicalTrendModelSet>(await File.ReadAllTextAsync(Path.Combine(folder, "modelset.json")))!;
            var service = new TechnicalTrendAnalysisService(new TechnicalTrendPredictor());

            var forecast = service.Analyze(manifest, Series(), At(2300));

            Assert.That(forecast.Horizons.Select(item => item.Probabilities.Count), Is.EqualTo(new[] { 5, 3, 3 }));
            Assert.That(forecast.Horizons.All(item => Math.Abs(item.Probabilities.Values.Sum() - 1) < 1e-12), Is.True);
            Assert.That(forecast.PredictiveValidation, Is.EqualTo("NotEstablished"));
            var altered = manifest.Horizons.ToArray();
            altered[1] = altered[1] with { Classes = ["Bullish", "Neutral", "Bearish"] };
            Assert.Throws<ArgumentException>(() => service.Analyze(new TechnicalTrendModelSet(altered, manifest.Models), Series(), At(2300)));
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            File.Delete(folder + ".plan.json");
        }
    }

    private static TechnicalMlSplit Split(TechnicalTrendProtocol protocol)
    {
        double[] returns = [-.3, -.1, 0, .1, .3];
        TechnicalMlRow Row(int i)
        {
            var features = Enumerable.Range(0, TechnicalMlDataset.FeatureCount).Select(j => (float)(i % 5 + j * .01)).ToArray();
            return new("A", At(i), features, At(i + protocol.HorizonSessions), returns[i % 5], returns[i % 5] > 0);
        }
        return new(Enumerable.Range(100, 200).Select(Row).ToArray(), Enumerable.Range(600, 100).Select(Row).ToArray(),
            Enumerable.Range(1000, 50).Select(Row).ToArray(), At(600), At(1000));
    }

    [Test]
    public async Task Campaign_CustomHorizonAndPredeclaredLogistic_UsesConfiguredModelAndRejectsUnsafePlan()
    {
        var folder = Path.Combine(Path.GetTempPath(), "trend-custom-" + Guid.NewGuid().ToString("N"));
        var protocol = new TechnicalTrendProtocol("CustomTen", 10, [-.02, .02], Classes: ["Down", "Flat", "Up"],
            Features: ["return5", "rsi14"], Calibration: new(MinimumInverseTemperature: .5, MaximumInverseTemperature: 2, SearchIterations: 12));
        var request = new TechnicalTrendCampaignRequest("custom-control", [Series()], [protocol],
            [new("chosen", At(1200), At(2200), At(2250))], At(2800), Algorithms: [TechnicalMlAlgorithm.LogisticRegression],
            ForecastAlgorithm: TechnicalMlAlgorithm.LogisticRegression, ForecastFoldId: "chosen");
        try
        {
            await TechnicalTrendCampaign.RunAsync(request, folder);
            var manifest = JsonSerializer.Deserialize<TechnicalTrendModelSet>(await File.ReadAllTextAsync(Path.Combine(folder, "modelset.json")))!;

            Assert.That(manifest.Models.Single().Algorithm, Is.EqualTo(TechnicalMlAlgorithm.LogisticRegression));
            Assert.That(manifest.Models.Single().CalibrationInverseTemperature, Is.InRange(.5, 2));
            Assert.That(new TechnicalTrendAnalysisService(new TechnicalTrendPredictor()).Analyze(manifest, Series(), At(2300)).Horizons,
                Has.Length.EqualTo(1));
            Assert.ThrowsAsync<ArgumentException>(() => TechnicalTrendCampaign.RunAsync(request with { ForecastFoldId = "missing" }, folder + "-bad"));
            Assert.ThrowsAsync<ArgumentException>(() => TechnicalTrendCampaign.RunAsync(request with { Algorithms = [] }, folder + "-bad"));
            Assert.ThrowsAsync<ArgumentException>(() => TechnicalTrendCampaign.RunAsync(request with { Horizons = [protocol, protocol] }, folder + "-bad"));
            Assert.ThrowsAsync<OperationCanceledException>(() => TechnicalTrendCampaign.RunAsync(request, folder + "-cancel", new CancellationToken(true)));
            Assert.That(File.Exists(folder + "-bad.plan.json"), Is.False);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
            File.Delete(folder + ".plan.json");
        }
    }

    private static TechnicalMlSeries Series() => new("A", "SplitAdjustedOHLCNoDividends", Enumerable.Range(0, 3000).Select(i =>
    {
        var price = 100 * Math.Exp(.3 * Math.Sin(i * .027) + .12 * Math.Sin(i * .11));
        return new TechnicalMlBar(DateOnly.FromDateTime(At(i).UtcDateTime), At(i), price, price * 1.01, price * .99, price);
    }).ToArray());

    private static DateTimeOffset At(int day) => DateTimeOffset.UnixEpoch.AddDays(day).AddHours(22);
}

