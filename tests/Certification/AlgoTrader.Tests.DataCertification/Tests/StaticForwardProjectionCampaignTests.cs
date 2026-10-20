using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.Prediction;

namespace AlgoTrader.Tests.DataCertification.Tests;

public sealed class StaticForwardProjectionCampaignTests
{
    [Test]
    public async Task FitAndProjectAsync_JsonArtifacts_ReplaysPastTablesAndPreservesExistingFiles()
    {
        var folder = Path.Combine(Path.GetTempPath(), "static-forward-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var fitPath = Path.Combine(folder, "fit.json");
        var modelPath = Path.Combine(folder, "model.json");
        var requestPath = Path.Combine(folder, "request.json");
        var outputPath = Path.Combine(folder, "projection.json");
        try
        {
            var fingerprint = new string('A', 64);
            var options = new StaticForwardOptions { ProtocolFingerprint = fingerprint };
            var rows = Enumerable.Range(0, 60).Select(i => new StaticForwardObservation("A", DateTimeOffset.UnixEpoch.AddDays(i),
                DateTimeOffset.UnixEpoch.AddDays(i + 5), 0.8, 0.8, "Bull", 0.01, 0.02, 2)).ToArray();
            var fit = new StaticForwardFitRequest(rows, new() { ["A"] = DateTimeOffset.UnixEpoch.AddDays(90) },
                DateTimeOffset.UnixEpoch.AddDays(100), options);
            await File.WriteAllTextAsync(fitPath, JsonSerializer.Serialize(fit));
            var request = new StaticForwardRequest("A", DateTimeOffset.UnixEpoch.AddDays(110), 0.8, 0.8,
                "Bull", 0.01, ProtocolFingerprint: fingerprint);
            await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(request));

            await StaticForwardProjectionCampaign.FitAsync(fitPath, modelPath);
            await StaticForwardProjectionCampaign.ProjectAsync(requestPath, modelPath, outputPath);

            var modelBytes = await File.ReadAllBytesAsync(modelPath);
            using var result = JsonDocument.Parse(await File.ReadAllBytesAsync(outputPath));
            Assert.That(result.RootElement.GetProperty("Forecast").GetProperty("MostLikelyClass").GetInt32(), Is.EqualTo(2));
            Assert.That(result.RootElement.GetProperty("Forecast").GetProperty("HistoricalReliability").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.ThrowsAsync<IOException>(() => StaticForwardProjectionCampaign.FitAsync(fitPath, modelPath));
            Assert.ThrowsAsync<IOException>(() => StaticForwardProjectionCampaign.ProjectAsync(requestPath, modelPath, outputPath));
            Assert.That(await File.ReadAllBytesAsync(modelPath), Is.EqualTo(modelBytes));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
