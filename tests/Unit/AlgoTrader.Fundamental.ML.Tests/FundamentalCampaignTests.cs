using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Ensemble.ML;
using AlgoTrader.Fundamental.Features;
using AlgoTrader.Fundamental.Research;
using AlgoTrader.Macro.ML;
using AlgoTrader.Technical.ML;
using NUnit.Framework;

namespace AlgoTrader.Fundamental.ML.Tests;

[TestFixture]
public sealed class FundamentalCampaignTests
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task RunAsync_RetainedCorporateInputs_TrainsArchivesReplaysAndRejectsTampering(bool eightFactor)
    {
        var root = Path.Combine(Path.GetTempPath(), "fundamental-campaign-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "sources", "sec"));
        try
        {
            var sourceDirectory = Path.Combine(root, "sources");
            var captures = new List<object>();
            foreach (var (symbol, cik) in new[] { ("AAPL", 320193), ("XOM", 34088) })
            {
                var concepts = new Dictionary<string, object>();
                foreach (var concept in new[] { "Revenues", "NetIncomeLoss", "OperatingIncomeLoss", "NetCashProvidedByUsedInOperatingActivities", "Assets" })
                {
                    var facts = Enumerable.Range(2010, 13).Select(year =>
                    {
                        var assets = concept == "Assets";
                        var scale = concept switch
                        {
                            "Assets" => 5.0,
                            "NetIncomeLoss" => 0.14,
                            "OperatingIncomeLoss" => 0.2,
                            "NetCashProvidedByUsedInOperatingActivities" => 0.18,
                            _ => 1.0
                        };
                        var fact = new Dictionary<string, object>
                        {
                            ["end"] = $"{year}-12-31",
                            ["val"] = (1000 + (year - 2010) * 90) * scale,
                            ["filed"] = $"{year + 1}-02-15",
                            ["form"] = "10-K",
                            ["accn"] = $"{cik}-{year}"
                        };
                        if (!assets)
                        {
                            fact["start"] = $"{year}-01-01";
                        }
                        return fact;
                    }).ToArray();
                    concepts[concept] = new
                    {
                        units = new Dictionary<string, object> { ["USD"] = facts }
                    };
                }
                var bytes = JsonSerializer.SerializeToUtf8Bytes(new
                {
                    cik,
                    facts = new Dictionary<string, object> { ["us-gaap"] = concepts }
                });
                var relative = $"sec/{symbol}.companyfacts.json";
                await File.WriteAllBytesAsync(Path.Combine(sourceDirectory, relative), bytes);
                captures.Add(new
                {
                    Path = relative,
                    Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
                    ObservedAt = "2026-10-26T00:00:00Z",
                    Status = "Captured"
                });
            }
            await File.WriteAllTextAsync(Path.Combine(sourceDirectory, "manifest.json"), JsonSerializer.Serialize(captures));
            var bars = new List<TechnicalMlBar>();
            for (var date = new DateOnly(2012, 1, 1); date < new DateOnly(2023, 7, 1); date = date.AddDays(1))
            {
                if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                {
                    continue;
                }
                var price = 100 + 8 * Math.Sin(bars.Count * 0.2) + bars.Count * 0.01;
                bars.Add(new(date, new DateTimeOffset(date.ToDateTime(new TimeOnly(21)), TimeSpan.Zero), price, price + 1, price - 1, price));
            }
            var marketPath = Path.Combine(root, "series.json");
            await File.WriteAllTextAsync(marketPath, JsonSerializer.Serialize(new[]
            {
                new TechnicalMlSeries("AAPL", "SplitAdjustedOHLCNoDividends", bars.ToArray()),
                new TechnicalMlSeries("XOM", "SplitAdjustedOHLCNoDividends", bars.ToArray())
            }));
            var protocol = new TechnicalTrendProtocol("Short", 5, [-0.015, 0.015], MinimumClassSupport: 3,
                Classes: ["Down", "Stable", "Up"], Features: ["return5", "rsi14"],
                Training: new TechnicalTrendTrainingOptions(LogisticIterations: 30),
                Support: new TechnicalTrendSupportOptions(20, 10, 20, 10, 20, 10));
            var request = new FundamentalStudyRequest("synthetic-campaign-fixture", marketPath, sourceDirectory, "Corporate",
                ["AAPL"], ["XOM"], [protocol],
                [new("history", At(2016), At(2019), At(2021).AddDays(46), At(2021).AddMonths(3)),
                    new("fixture", At(2018), At(2021), At(2023).AddDays(46), At(2023).AddMonths(3))], At(2023).AddMonths(6),
                FundamentalFeatures: ["RevenueYoY", "NetMargin", "CfoToAssets", "Accruals", "NetIncomeYoY", "AssetsGrowthYoY"],
                L2Grid: [0.1], HistoryYears: [0], MinimumClassSupport: 3, MinimumCalibrationRows: 20,
                MinimumCalibrationDates: 10, MinimumWeightRows: 20, MinimumWeightDates: 10, MaximumFeatureAgeDays: 180,
                MinimumFeatureCoverage: 1, ProducerCalibrationMonths: 12, LearnedFusion: new LearnedEnsembleOptions(MinimumClassSupport: 3,
                    MinimumTrainingDates: 20, MinimumCalibrationRows: 20, MinimumCalibrationDates: 10));
            if (eightFactor)
            {
                request = request with { Profile = CorporateFeatureProfiles.Eight, FundamentalFeatures = null };
                Assert.DoesNotThrow(request.Validate);
                Assert.Throws<ArgumentException>(() => (request with { FundamentalFeatures = ["NetMargin"] }).Validate());
            }
            var requestJson = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(request))!;
            requestJson["ObservationStart"] = "2013-01-01T00:00:00Z";
            requestJson["Folds"]![0]!["IsOofHistoryOnly"] = true;
            request = JsonSerializer.Deserialize<FundamentalStudyRequest>(requestJson.ToJsonString())!;
            var output = Path.Combine(root, "study");

            await FundamentalComparisonStudy.RunAsync(request, output);
            var testJson = new JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
            var savedFeatures = JsonSerializer.Deserialize<FundamentalFeatureSnapshot[]>(await File.ReadAllTextAsync(Path.Combine(output, "feature-snapshots.json")), testJson)!;
            if (eightFactor)
            {
                Assert.That(savedFeatures.All(row => row.Profile == CorporateFeatureProfiles.Eight
                    && row.FeatureNames.SequenceEqual(CorporateFeatureProfiles.Names(CorporateFeatureProfiles.Eight))), Is.True);
            }
            Assert.That(savedFeatures.All(row => row.DecisionAt >= At(2013)), Is.True, "Warm-up prices must never become learning observations before the declared start.");
            var technicalArtifact = JsonSerializer.Deserialize<TechnicalTrendModel>(await File.ReadAllTextAsync(Path.Combine(output, "Short-fixture", "technical.model.json")), testJson)!;
            using var support = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "Short-fixture", "support.json")));
            Assert.That(technicalArtifact.TrainingRows, Is.GreaterThan(support.RootElement.GetProperty("Training").GetProperty("Rows").GetInt32()),
                "Technical fitting must retain dates lacking fundamental coverage.");
            var checkedRows = await FundamentalStudyReplay.VerifyAsync(output, marketPath);
            var finalRows = JsonSerializer.Deserialize<FundamentalStudyObservation[]>(await File.ReadAllTextAsync(Path.Combine(output, "observations.json")))!.Count(row => row.Fold == "fixture");
            using var predictions = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "learned-fusion", "observations.json")));

            Assert.That(checkedRows, Is.GreaterThan(0));
            Assert.That(predictions.RootElement.GetArrayLength(), Is.EqualTo(finalRows));
            Assert.That(predictions.RootElement.EnumerateArray().All(row => row.GetProperty("Mode").GetString() == "LearnedFusion"), Is.True);
            Assert.That(File.Exists(Path.Combine(output, "learned-fusion", "Short-fixture", "coefficients.json")), Is.True);
            var treeOutput = Path.Combine(root, "lightgbm");
            await LightGbmMetaComparisonStudy.RunAsync(output, new LightGbmMetaOptions(Partition: new LearnedEnsembleOptions(
                MinimumClassSupport: 3, MinimumTrainingDates: 20, MinimumCalibrationRows: 20, MinimumCalibrationDates: 10)),
                new Dictionary<string, string> { ["AAPL"] = "Equity", ["XOM"] = "Equity" }, [], treeOutput);
            using var treePredictions = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(treeOutput, "observations.json")));
            Assert.That(File.Exists(Path.Combine(treeOutput, "context-snapshots.json")), Is.True);
            Assert.That(treePredictions.RootElement.GetArrayLength(), Is.EqualTo(finalRows));
            Assert.That(treePredictions.RootElement.EnumerateArray().All(row => row.GetProperty("Mode").GetString() == "LightGbmMeta"), Is.True);
            Assert.That(File.Exists(Path.Combine(output, "Short-fixture", "oof-technical.model.json")), Is.True);
            using var finalSource = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "Short-fixture", "technical.model.json")));
            using var oofSource = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "Short-fixture", "oof-technical.model.json")));
            Assert.That(finalSource.RootElement.GetProperty("TrainingKnowledgeThrough").GetDateTimeOffset(), Is.GreaterThan(oofSource.RootElement.GetProperty("TrainingKnowledgeThrough").GetDateTimeOffset()));
            Assert.That(File.Exists(Path.Combine(output, "data-certificate.json")), Is.True);
            var macroOutput = Path.Combine(root, "macro-three-experts");
            var vintages = Enumerable.Range(0, 180).SelectMany(index =>
            {
                var month = new DateOnly(2010, 1, 1).AddMonths(index);
                var available = new DateTimeOffset(month.AddMonths(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                return new[] { ("FEDFUNDS", 1 + index % 12 * .1), ("CPIAUCSL", 200 + index), ("UNRATE", 4 + index % 6 * .1) }
                    .Select(pair => new NativeMacroVintage(pair.Item1 + index, pair.Item1, month, pair.Item2, available, "synthetic-capture", available));
            }).Where(row => row.AvailableAtUtc <= At(2023)).ToArray();
            var macroOptions = new MacroMlOptions(protocol.TargetId, 5, "USD", protocol.ClassNames.ToArray(),
                NumberOfIterations: 10, MinimumClassSupport: 3, MinimumTrainingDates: 40, MinimumCalibrationDates: 20);
            var metaOptions = new LightGbmMetaOptions(NumberOfIterations: 10, Partition: new LearnedEnsembleOptions(
                MinimumClassSupport: 3, MinimumTrainingDates: 20, MinimumCalibrationRows: 20, MinimumCalibrationDates: 10));
            var assets = new Dictionary<string, string> { ["AAPL"] = "Equity", ["XOM"] = "Equity" };
            await MacroMetaComparisonStudy.RunAsync(output, vintages, macroOptions, metaOptions, assets, macroOutput);
            var macroPredictions = JsonSerializer.Deserialize<MacroMetaObservation[]>(await File.ReadAllTextAsync(Path.Combine(macroOutput, "observations.json")))!;
            Assert.That(macroPredictions.Length, Is.EqualTo(finalRows), "OOF preparation folds must not enter final evaluation metrics.");
            Assert.That(macroPredictions.Where(row => row.UnavailableReason is null).All(row => row.TechnicalFundamentalMacro is { Length: 3 } && Math.Abs(row.TechnicalFundamentalMacro.Sum() - 1) < 1e-9), Is.True);
            Assert.That(macroPredictions.Any(row => row.UnavailableReason == "MissingOrStaleMacroFeatures" && row.TechnicalFundamentalMacro is null), Is.True);
            Assert.That(macroPredictions.Any(row => !string.IsNullOrWhiteSpace(row.MacroModelId)), Is.True);
            Assert.That(File.Exists(Path.Combine(macroOutput, "summary.json")), Is.True);
            var legacyMeta = JsonSerializer.Deserialize<LightGbmMetaModel>(await File.ReadAllTextAsync(Path.Combine(macroOutput, "fixture", "three-expert.model.json")))!;
            var ablationOptions = legacyMeta.Options;
            var ablationProtocol = new MetaAblationProtocol([new("tree-TFM", ablationOptions with { ExpertSubset = ["Technical", "Fundamental", "Macro"] }),
                new("tree-T", ablationOptions with { ExpertSubset = ["Technical"] })], ReferenceBlendAlphas: [.5, 1]);
            var ablationOutput = Path.Combine(root, "ablation");
            await MetaAblationStudy.RunAsync(output, macroOutput, ablationProtocol, ablationOutput);
            var ablationRows = JsonSerializer.Deserialize<MetaAblationObservation[]>(await File.ReadAllTextAsync(Path.Combine(ablationOutput, "observations.json")))!;
            Assert.That(ablationRows.Length, Is.EqualTo(macroPredictions.Count(row => row.Macro is not null)));
            Assert.That(ablationRows.All(row => row.Forecasts["Selected"].SequenceEqual(row.Forecasts[row.Selected])), Is.True);
            Assert.That(ablationRows.All(row => row.Forecasts.ContainsKey("NativeTrainingPrior")), Is.True);
            Assert.That(File.Exists(Path.Combine(ablationOutput, "summary.json")), Is.True);
            using var selectionProof = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(ablationOutput, "fixture", "selection.json")));
            Assert.That(selectionProof.RootElement.GetProperty("InnerKnowledgeThrough").GetDateTimeOffset(), Is.LessThan(selectionProof.RootElement.GetProperty("SelectionStart").GetDateTimeOffset()));
            Assert.That(selectionProof.RootElement.GetProperty("SelectionKnowledgeThrough").GetDateTimeOffset(), Is.LessThan(selectionProof.RootElement.GetProperty("OuterStart").GetDateTimeOffset()));
            Assert.Throws<ArgumentException>(() => (ablationProtocol with { Candidates = [new("Uniform", ablationOptions)] }).Validate());

            Assert.ThrowsAsync<IOException>(() => MetaAblationStudy.RunAsync(output, macroOutput, ablationProtocol, ablationOutput));
            Assert.Throws<ArgumentException>(() => (ablationProtocol with { SelectionFraction = .9 }).Validate());
            Assert.Throws<ArgumentException>(() => (ablationProtocol with { ReferenceBlendAlphas = [-1] }).Validate());
            var testFoldPath = Path.Combine(macroOutput, "fixture", "meta-inputs.json");
            var sourceInputs = await File.ReadAllTextAsync(testFoldPath);
            await File.WriteAllTextAsync(testFoldPath, sourceInputs.Replace("OutOfSample", "InSample"));
            Assert.ThrowsAsync<InvalidDataException>(() => MetaAblationStudy.RunAsync(output, macroOutput, ablationProtocol, Path.Combine(root, "altered-oof")));

            Assert.ThrowsAsync<ArgumentException>(() => MacroMetaComparisonStudy.RunAsync(output, vintages, macroOptions, metaOptions, assets, macroOutput));
            Assert.ThrowsAsync<ArgumentException>(() => MacroMetaComparisonStudy.RunAsync(output, vintages, macroOptions with { TargetId = "wrong" }, metaOptions, assets, Path.Combine(root, "wrong-target")));
            Assert.ThrowsAsync<IOException>(() => FundamentalComparisonStudy.RunAsync(request, output));
            await File.AppendAllTextAsync(Path.Combine(sourceDirectory, "sec", "AAPL.companyfacts.json"), " ");
            Assert.ThrowsAsync<InvalidDataException>(() => FundamentalComparisonStudy.RunAsync(request, Path.Combine(root, "tampered")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static DateTimeOffset At(int year) => new(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
}
