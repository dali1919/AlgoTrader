using System.Text.Json;
using AlgoTrader.HostV6;
using AlgoTrader.Prediction;

namespace AlgoTrader.Tests.DataCertification.Tests;

public sealed class StaticForwardCampaignTests
{
    [Test]
    public async Task RunAsync_ExplicitChronologicalRequest_ArchivesSelectedAndAblationTablesWithoutOverwrite()
    {
        var root = Path.Combine(Path.GetTempPath(), "forward-campaign-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var requestPath = Path.Combine(root, "request.json");
        var output = Path.Combine(root, "output");
        try
        {
            await File.WriteAllTextAsync(requestPath, JsonSerializer.Serialize(Request()));

            await StaticForwardCampaign.RunAsync(requestPath, output);

            Assert.That(Directory.GetFiles(output, "*.model.json"), Has.Length.EqualTo(5));
            var predictionBytes = await File.ReadAllBytesAsync(Path.Combine(output, "predictions.jsonl"));
            using var prediction = JsonDocument.Parse(predictionBytes);
            Assert.That(prediction.RootElement.GetProperty("SelectedFeature").GetString(), Is.EqualTo("StateScore"));
            Assert.That(File.Exists(Path.Combine(output, "request.json")), Is.True);
            Assert.That(File.Exists(Path.Combine(output, "plan.json")), Is.True);
            Assert.ThrowsAsync<InvalidOperationException>(() => StaticForwardCampaign.RunAsync(requestPath, output));
            Assert.That(await File.ReadAllBytesAsync(Path.Combine(output, "predictions.jsonl")), Is.EqualTo(predictionBytes));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task RunAsync_FuturePerturbation_PreservesPastSelectionTablesAndFirstForecast()
    {
        var root = Path.Combine(Path.GetTempPath(), "forward-causal-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var baselinePath = Path.Combine(root, "baseline.json");
        var mutationPath = Path.Combine(root, "mutation.json");
        var output = Path.Combine(root, "first");
        var changedOutput = Path.Combine(root, "changed");
        try
        {
            var request = Request();
            var mutation = request with
            {
                SourceFingerprint = new string('C', 64),
                Observations = request.Observations.Select((row, index) => index > 130 ? row with
                {
                    StateScore = -row.StateScore, MomentumScore = -row.MomentumScore,
                    ForwardLogReturn = -row.ForwardLogReturn, Outcome = row.Outcome == 1 ? 1 : 2 - row.Outcome
                } : row).ToArray()
            };
            await File.WriteAllTextAsync(baselinePath, JsonSerializer.Serialize(request));
            await File.WriteAllTextAsync(mutationPath, JsonSerializer.Serialize(mutation));

            await StaticForwardCampaign.RunAsync(baselinePath, output);
            await StaticForwardCampaign.RunAsync(mutationPath, changedOutput);

            foreach (var model in Directory.GetFiles(output, "*.model.json"))
            {
                Assert.That(await File.ReadAllBytesAsync(Path.Combine(changedOutput, Path.GetFileName(model))),
                    Is.EqualTo(await File.ReadAllBytesAsync(model)));
            }
            Assert.That(await File.ReadAllBytesAsync(Path.Combine(changedOutput, "predictions.jsonl")),
                Is.EqualTo(await File.ReadAllBytesAsync(Path.Combine(output, "predictions.jsonl"))));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void RunAsync_ObservationOutsideDeclaredSessions_RejectsCalendarMismatch()
    {
        var root = Path.Combine(Path.GetTempPath(), "forward-calendar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "request.json");
        try
        {
            var request = Request();
            request.Sessions["A"] = request.Sessions["A"].Where(time => time != request.Observations[130].AsOf).ToArray();
            File.WriteAllText(path, JsonSerializer.Serialize(request));

            Assert.ThrowsAsync<ArgumentException>(() => StaticForwardCampaign.RunAsync(path, Path.Combine(root, "output")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public void RunAsync_ChangedHorizonWithUnchangedFiveSessionLabels_RejectsFinancialMismatch()
    {
        var root = Path.Combine(Path.GetTempPath(), "forward-horizon-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "request.json");
        try
        {
            var request = Request();
            request = request with { Options = request.Options with { HorizonSessions = 20 }, InnerEmbargoSessions = 20 };
            File.WriteAllText(path, JsonSerializer.Serialize(request));

            Assert.ThrowsAsync<ArgumentException>(() => StaticForwardCampaign.RunAsync(path, Path.Combine(root, "output")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static StaticForwardCampaignRequest Request()
    {
        var rows = Enumerable.Range(0, 160).Select(i => new StaticForwardObservation("A", DateTimeOffset.UnixEpoch.AddDays(i),
            DateTimeOffset.UnixEpoch.AddDays(i + 5), (i % 3 - 1) * 0.8, (i % 3 - 1) * 0.8,
            "Transition", 0.01, (i % 3 - 1) * 0.02, i % 3, MomentumChangeScore: 0))
            .Select((row, index) => index >= 155 ? row with { Outcome = null, OutcomeKnownAt = null, ForwardLogReturn = null } : row).ToArray();
        return new(rows, new() { ["A"] = rows.Select(row => row.AsOf).ToArray() },
            [new("test", DateTimeOffset.UnixEpoch.AddDays(120),
                new() { ["A"] = DateTimeOffset.UnixEpoch.AddDays(110) }, [new("A", rows[130].AsOf)])],
            new()
            {
                ProtocolFingerprint = new string('A', 64), BinPriorStrength = 0, AssetPriorStrength = 0,
                MinimumAssetSupport = 1, MinimumCellSupport = 2, MinimumGlobalSupport = 1
            }, new string('B', 64));
    }
}
