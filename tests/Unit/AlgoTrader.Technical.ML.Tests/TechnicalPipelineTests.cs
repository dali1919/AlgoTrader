using System.Text.Json;
using AlgoTrader.MachineLearning;
using AlgoTrader.Persistence.MachineLearning.Sqlite;
using AlgoTrader.Technical.ML;
using NUnit.Framework;

namespace AlgoTrader.Technical.ML.Tests;

public sealed class TechnicalPipelineTests
{
    [Test]
    public async Task Pipeline_RealTrainingAndFeatureDatabase_RetainsRejectedCandidateAndSkipsEarlyRetraining()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ml-pipeline-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var store = new SqliteMlResearchStore("Data Source=" + Path.Combine(folder, "ml.db"), "technical");
            var pipeline = new TechnicalMlPipeline(store, new TechnicalMlPredictor());
            var request = Request();

            var result = await pipeline.RunAsync(request, Path.Combine(folder, "campaign"));

            Assert.That(result.Status, Is.EqualTo("CandidateRetainedValidationFailed"));
            Assert.That(result.FeaturesStored, Is.EqualTo(1082));
            Assert.That(result.Decision!.Rows, Is.EqualTo(100));
            Assert.That(result.CurrentId, Is.Null);
            var artifact = await store.ReadArtifactAsync(result.CandidateId!);
            var model = JsonSerializer.Deserialize<TechnicalMlModel>(artifact!.Payload)!;
            var row = TechnicalMlDataset.Build(request.Series[0], request.Protocol, request.Benchmark).First(value => value.AsOf == At(1000));
            var analysis = new TechnicalMlAnalysisService(new TechnicalMlPredictor()).Analyze(model, row);
            Assert.That(analysis.TargetId, Is.EqualTo(request.Protocol.TargetId));
            Assert.That(analysis.TechnicalScore, Is.EqualTo(100 * analysis.Probability));
            Assert.That(analysis.Context.Kind, Is.EqualTo("DescriptiveContextNotModelAttribution"));
            Assert.That(File.Exists(Path.Combine(folder, "campaign/promotion-evidence.json")), Is.True);
            Assert.That((await pipeline.RunAsync(request, Path.Combine(folder, "not-created"))).Status, Is.EqualTo("NotDue"));
            Assert.That(Directory.Exists(Path.Combine(folder, "not-created")), Is.False);
            Assert.That((await store.ReadRegistryAsync()).CurrentId, Is.Null);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public void Contracts_InvalidSnapshotsArtifactsAndSignals_FailClosed()
    {
        Assert.Throws<ArgumentException>(() => MlFeatureSnapshot.Create("technical", "A", At(10), At(9), "schema", new string('A', 64), [1]));
        Assert.Throws<ArgumentException>(() => MlFeatureSnapshot.Create("technical", "A", At(10), At(11), "schema", new string('A', 64), [float.NaN]));
        Assert.Throws<ArgumentException>(() => MlModelArtifact.Create("technical", "t", "s", At(9), []).Validate());
        Assert.Throws<ArgumentException>(() => MlMetaFeatures.Assemble([], [], "t", 63, "USD", At(10)));
        Assert.Throws<ArgumentException>(() => TechnicalMarketContext.Describe(new("A", At(10), [1], new string('A', 64))));
        Assert.Throws<ArgumentException>(() => new TechnicalMlProtocol(TargetKind: "BenchmarkExcessReturn").Validate());
        Assert.Throws<ArgumentException>(() => new TechnicalMlProtocol(BenchmarkSymbol: "unexpected").Validate());
        Assert.That(new TechnicalMlProtocol().TargetId, Is.EqualTo(new TechnicalMlProtocol(Seed: 999).TargetId));
        Assert.That(new TechnicalMlProtocol().TargetId, Is.Not.EqualTo(new TechnicalMlProtocol(Currency: "EUR").TargetId));
        var bars = TechnicalArchitectureTests.Bars(300);
        bars[250] = bars[250] with { VolumeQualified = true, Volume = -1 };
        Assert.Throws<ArgumentException>(() => TechnicalFeatureBuilder.Build(new("A", "SplitAdjustedOHLCNoDividends", bars)));
        var flat = bars.Select(bar => bar with { Open = 100, High = 100, Low = 100, Close = 100, Volume = null, VolumeQualified = false }).ToArray();
        Assert.That(TechnicalFeatureBuilder.Build(new("A", "SplitAdjustedOHLCNoDividends", flat)).All(row => row.Features.All(float.IsFinite)), Is.True);
    }

    private static TechnicalMlCampaignRequest Request()
    {
        var benchmark = TechnicalArchitectureTests.Bars(1400).Select((bar, i) =>
        {
            var price = 100 * Math.Exp(.0001 * i + .04 * Math.Sin(i * .02));
            return bar with { Open = price, Close = price, High = price * 1.02, Low = price * .98 };
        }).ToArray();
        return new("synthetic-relative-v2", [new("A", "SplitAdjustedOHLCNoDividends", TechnicalArchitectureTests.Bars(1400))],
            new(TargetReturn: 0, TargetKind: "BenchmarkExcessReturn", BenchmarkSymbol: "B"),
            [new("fold-1", At(700), At(1000), At(1100))], At(1300), new("B", "SplitAdjustedOHLCNoDividends", benchmark));
    }

    private static DateTimeOffset At(int day) => TechnicalArchitectureTests.At(day);
}
