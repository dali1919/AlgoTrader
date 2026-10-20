using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.Prediction;
using Microsoft.Extensions.DependencyInjection;

namespace AlgoTrader.Tests.DataCertification.Tests;

public sealed class StaticTechnicalScoringCampaignTests
{
    [Test]
    public async Task RunAsync_JsonConfiguration_RecordsReplayableSnapshotAndRefusesOverwrite()
    {
        var folder = Path.Combine(Path.GetTempPath(), "static-scoring-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var configurationPath = Path.Combine(folder, "configuration.json");
        var inputPath = Path.Combine(folder, "input.json");
        var outputPath = Path.Combine(folder, "result.json");
        try
        {
            await StaticTechnicalScoringCampaign.WriteDefaultConfigurationAsync(configurationPath);
            var configuration = JsonSerializer.Deserialize<StaticTechnicalConfiguration>(await File.ReadAllTextAsync(configurationPath));
            Assert.That(configuration, Is.Not.Null);
            var bars = Enumerable.Range(0, 530).Select(i => new StaticTechnicalBar(DateTimeOffset.UnixEpoch.AddDays(i),
                DateTimeOffset.UnixEpoch.AddDays(i).AddHours(22), 100 + i * 0.1, 101 + i * 0.1, 99 + i * 0.1,
                1000, true, "SplitAdjustedOhlcAsOfDecision-v1", "qualified-test", new string('A', 64), true)).ToArray();
            var request = new StaticTechnicalScoringRequest("A", bars[^1].AvailableAt, bars);
            await File.WriteAllTextAsync(inputPath, JsonSerializer.Serialize(request));

            await StaticTechnicalScoringCampaign.RunAsync(inputPath, configurationPath, outputPath);

            var bytes = await File.ReadAllBytesAsync(outputPath);
            using var json = JsonDocument.Parse(bytes);
            var result = json.RootElement.GetProperty("Result");
            Assert.That(result.GetProperty("WeightSnapshot").GetProperty("FactorWeights").GetProperty("Trend").GetDouble(), Is.EqualTo(0.4));
            var services = new ServiceCollection().AddStaticTechnicalScoring(configuration ?? throw new InvalidOperationException());
            using var provider = services.BuildServiceProvider();
            var replay = provider.GetRequiredService<StaticTechnicalScoringService>().Score("A", request.DecisionAt, bars);
            Assert.That(result.GetProperty("SnapshotId").GetString(), Is.EqualTo(replay.SnapshotId));
            Assert.That(result.GetProperty("Score").GetDouble(), Is.EqualTo(replay.Score));
            Assert.ThrowsAsync<IOException>(() => StaticTechnicalScoringCampaign.RunAsync(inputPath, configurationPath, outputPath));
            Assert.That(await File.ReadAllBytesAsync(outputPath), Is.EqualTo(bytes));
            Assert.ThrowsAsync<IOException>(() => StaticTechnicalScoringCampaign.WriteDefaultConfigurationAsync(configurationPath));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Test]
    public void AddStaticTechnicalScoring_RegisteredProvider_PreservesDynamicOverride()
    {
        var configuration = new StaticTechnicalConfiguration { Version = "custom" };
        var services = new ServiceCollection();
        services.AddSingleton<IStaticTechnicalWeightProvider>(new ConfiguredStaticTechnicalWeightProvider(configuration));

        services.AddStaticTechnicalScoring(new());
        using var provider = services.BuildServiceProvider();
        var snapshot = provider.GetRequiredService<IStaticTechnicalWeightProvider>()
            .GetSnapshot(new("A", DateTimeOffset.UnixEpoch, "Bull"));

        Assert.That(snapshot.SourceVersion, Is.EqualTo("custom"));
    }
}
