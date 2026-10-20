using System.Text.Json;
using System.Security.Cryptography;
using AlgoTrader.Domain;
using AlgoTrader.HostV6;
using AlgoTrader.Prediction;

if (args.Length == 3 && args[0] == "--static-forward-campaign")
{
    return await StaticForwardCampaign.RunAsync(args[1], args[2]);
}
if (args.Length == 3 && args[0] == "--static-forward-fit")
{
    return await StaticForwardProjectionCampaign.FitAsync(args[1], args[2]);
}
if (args.Length == 4 && args[0] == "--static-forward-project")
{
    return await StaticForwardProjectionCampaign.ProjectAsync(args[1], args[2], args[3]);
}
if (args.Length == 2 && args[0] == "--static-config")
{
    return await StaticTechnicalScoringCampaign.WriteDefaultConfigurationAsync(args[1]);
}
if (args.Length == 4 && args[0] == "--static")
{
    return await StaticTechnicalScoringCampaign.RunAsync(args[1], args[2], args[3]);
}
if (args.Length == 3 && args[2] == "--directional")
{
    return await DirectionalResearchCampaign.RunAsync(args[0], args[1]);
}
if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: ResearchBaselineRunner <repository-root> <new-output-directory> [--directional] | --static-forward-campaign <campaign.json> <new-output-directory> | --static-forward-fit <fit-request.json> <new-model.json> | --static-forward-project <request.json> <model.json> <new-output.json> | --static-config <new-config.json> | --static <request.json> <config.json> <new-output.json>");
    return 2;
}
var root = Path.GetFullPath(args[0]);
var output = Path.GetFullPath(args[1]);
if (Directory.Exists(output))
{
    Console.Error.WriteLine("A new output directory is required to preserve previous experiments.");
    return 2;
}
var source = Path.Combine(root, "docs/certification/evidence/lot2/scoped-reference-deployment/corpus");
using var manifest = JsonDocument.Parse(await File.ReadAllBytesAsync(Path.Combine(source, "manifest.json")));
var compressedHash = manifest.RootElement.GetProperty("CompressedSha256").GetString()!;
var decodedHash = manifest.RootElement.GetProperty("UncompressedSha256").GetString()!;
var protocol = new ResearchBaselineProtocol();
var series = RetainedResearchBaselineSource.Read(await File.ReadAllBytesAsync(Path.Combine(source, "retained-corpus.json.gz")),
    compressedHash, decodedHash, DateTimeOffset.UtcNow);
var cutoff = series.Min(row => row.Points[^1].DecisionAtUtc);
var folds = new List<ResearchBaselineFold>();
for (var start = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero); start < cutoff; start = start.AddMonths(3))
{
    folds.Add(new(start.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), start, start.AddMonths(3)));
}
// Persist the complete experiment plan before computing models or inspecting test scores.
Directory.CreateDirectory(output);
var json = new JsonSerializerOptions { WriteIndented = true };
var sourceFiles = new[] { "src", "tools", "scripts", ".github/workflows" }
    .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(root, folder), "*", SearchOption.AllDirectories))
    .Where(path => !path.Replace('\\', '/').Split('/').Any(part => part is "bin" or "obj" or "__pycache__")
        && new[] { ".cs", ".csproj", ".py", ".yml" }.Contains(Path.GetExtension(path)))
    .Append(Path.Combine(root, "AlgoTrader.sln")).Order(StringComparer.Ordinal)
    .ToDictionary(path => Path.GetRelativePath(root, path).Replace('\\', '/'),
        path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
await File.WriteAllTextAsync(Path.Combine(output, "source.json"), JsonSerializer.Serialize(new
{
    Commit = Environment.GetEnvironmentVariable("GITHUB_SHA"),
    Files = sourceFiles
}, json));
await File.WriteAllTextAsync(Path.Combine(output, "protocol.json"), JsonSerializer.Serialize(new
{
    protocol,
    Folds = folds,
    EvaluationCutoff = cutoff,
    compressedHash,
    decodedHash,
    TemporalMode = "HistoricalReconstruction",
    EvaluationType = "RetrospectiveDevelopment",
    ProspectiveValidation = false,
    PriceConvention = GrossReinvestmentSeries.Convention
}, json));
foreach (var item in series)
{
    var dataset = ResearchBaselineDatasetBuilder.Build(item, protocol);
    await File.WriteAllTextAsync(Path.Combine(output, item.Symbol + ".dataset.json"), JsonSerializer.Serialize(dataset, json));
}
var report = ResearchBaselineExperiment.Run(series, folds.ToArray(), protocol, cutoff);
await File.WriteAllTextAsync(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, json));
Console.WriteLine($"{report.Decision}: {report.Models.Length} models, {report.Predictions.Length} predictions; report={report.Id}");
return 0;
