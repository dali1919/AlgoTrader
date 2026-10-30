using System.Text.Json;
using HistoricalQualification;

if (args.Length != 2)
{
    throw new ArgumentException("Expected a qualification request JSON and a NEW output path.");
}
var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true };
var request = JsonSerializer.Deserialize<QualificationRequest>(await File.ReadAllTextAsync(args[0]), options)
    ?? throw new ArgumentException("Missing qualification request.");
var result = QualificationAudit.Run(request);
await using var output = new FileStream(args[1], FileMode.CreateNew, FileAccess.Write, FileShare.None);
await JsonSerializer.SerializeAsync(output, result, options);
