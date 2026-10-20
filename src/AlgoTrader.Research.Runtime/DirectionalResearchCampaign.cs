using System.Security.Cryptography;
using System.Text.Json;
using AlgoTrader.Domain;
using AlgoTrader.Prediction;

namespace AlgoTrader.HostV6;

public static class DirectionalResearchCampaign
{
    public static async Task<int> RunAsync(string repositoryRoot, string outputDirectory)
    {
        var root = Path.GetFullPath(repositoryRoot);
        var output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output) || File.Exists(output))
        {
            throw new InvalidOperationException("A new directory is required to preserve directional experiments.");
        }
        var source = Path.Combine(root, "docs/certification/evidence/lot2/scoped-reference-deployment/corpus");
        using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(source, "manifest.json")));
        var compressedHash = manifest.RootElement.GetProperty("CompressedSha256").GetString()!;
        var decodedHash = manifest.RootElement.GetProperty("UncompressedSha256").GetString()!;
        var series = RetainedResearchBaselineSource.Read(await File.ReadAllBytesAsync(Path.Combine(source, "retained-corpus.json.gz")),
            compressedHash, decodedHash, DateTimeOffset.UtcNow);
        var protocol = new DirectionalResearchProtocol();
        var cutoff = series.Min(row => row.Points[^1].DecisionAtUtc);
        var folds = new List<ResearchBaselineFold>();
        for (var start = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero); start < cutoff; start = start.AddMonths(3))
        {
            folds.Add(new(start.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), start, start.AddMonths(3)));
        }
        var files = new[] { "src", "tools", "scripts", ".github/workflows" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories))
            .Where(path => !path.Replace('\\', '/').Split('/').Any(part => part is "bin" or "obj" or "__pycache__")
                && new[] { ".cs", ".csproj", ".py", ".yml" }.Contains(Path.GetExtension(path)))
            .Append(Path.Combine(root, "AlgoTrader.sln")).Order(StringComparer.Ordinal)
            .ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'),
                path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
        Directory.CreateDirectory(output);
        var json = new JsonSerializerOptions { WriteIndented = true };
        await File.WriteAllTextAsync(Path.Combine(output, "source.json"), JsonSerializer.Serialize(new
        {
            Commit = Environment.GetEnvironmentVariable("GITHUB_SHA"),
            Files = files
        }, json));
        // Archive the fixed plan before fitting or inspecting any scores.
        await File.WriteAllTextAsync(Path.Combine(output, "protocol.json"), JsonSerializer.Serialize(new
        {
            protocol,
            Folds = folds,
            EvaluationCutoff = cutoff,
            LatestTrainingStart = cutoff.AddTicks(1),
            compressedHash,
            decodedHash,
            ClassOrder = new[] { "Down", "Stable", "Up" },
            FeatureOrder = new[] { "return1", "return5", "volatility", "drawdown", "trend20", "meanGap20", "logHalfWidth" },
            PriceConvention = "ReinvestGrossAtEventClose-v1",
            LevelUnit = "NormalizedGrossWealth; not an unadjusted currency quote",
            EvaluationType = "RetrospectiveDevelopment",
            InputScope = "HistoricalPricesOnly",
            ProspectiveValidation = false
        }, json));
        foreach (var item in series)
        {
            await File.WriteAllTextAsync(Path.Combine(output, item.Symbol + ".directional.json"), JsonSerializer.Serialize(new
            {
                item.Symbol,
                item.InstrumentId,
                item.SourceSha256,
                item.CalendarId,
                item.CatalogVersionId,
                Rows = DirectionalResearchDataset.Build(item, protocol)
            }, json));
        }
        var report = DirectionalResearchExperiment.Run(series, folds.ToArray(), protocol, cutoff);
        await File.WriteAllTextAsync(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, json));
        await File.WriteAllTextAsync(Path.Combine(output, "latest.json"), JsonSerializer.Serialize(new
        {
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            ForecastStatus = "RetrospectiveReconstructionNotProspectivelyRegistered",
            EvaluationCutoff = cutoff,
            ClassOrder = new[] { "Down", "Stable", "Up" },
            report.LatestModel,
            report.LatestForecasts,
            report.PredictiveValidation
        }, json));
        Console.WriteLine($"DirectionalResearchExecuted: {report.Models.Length} evaluation models; {report.Predictions.Length} predictions; {report.LatestForecasts.Length} latest forecasts; report={report.Id}");
        return 0;
    }
}
