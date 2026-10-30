using System.Text.Json;
using NativeFundamental;

namespace ScopeStudy;

public static class PointReturnStudy
{
    public static async Task RunAsync(string input, string originalFolds, string output)
    {
        if (Directory.Exists(output))
        {
            throw new ArgumentException("A new point-return study output is required.");
        }
        var rows = (await File.ReadAllLinesAsync(input)).Select(ResearchJson.Decode<PreparedRow>)
            .OrderBy(row => row.AsOf).ThenBy(row => row.Symbol, StringComparer.Ordinal).ToArray();
        StudyAdmission.Validate(rows);
        StudyTarget.ValidateRows(StudyTarget.Resolve("MediumRelativeSPY"), rows);
        Directory.CreateDirectory(output);
        await using var predictions = new StreamWriter(new FileStream(Path.Combine(output, "predictions.jsonl"), FileMode.CreateNew));
        var evidence = new List<object>();
        var original = JsonDocument.Parse(await File.ReadAllTextAsync(originalFolds)).RootElement;
        foreach (var fold in original.EnumerateArray().Where(value => value.GetProperty("status").GetString() == "Evaluated"))
        {
            var id = fold.GetProperty("fold").GetString()!;
            var calibrationStart = fold.GetProperty("calibrationStart").GetDateTimeOffset();
            var testStart = fold.GetProperty("testStart").GetDateTimeOffset();
            var testEnd = fold.GetProperty("testEnd").GetDateTimeOffset();
            var fitting = rows.Where(row => row.AsOf < calibrationStart && row.LabelEndAt < calibrationStart).ToArray();
            var test = rows.Where(row => row.AsOf >= testStart && row.AsOf < testEnd).ToArray();
            if (fitting.Length != fold.GetProperty("fittingRows").GetInt32() || test.Length != fold.GetProperty("testRows").GetInt32())
            {
                throw new InvalidDataException("Original common fold membership must be retained.");
            }
            var model = PointReturnAdapter.Train(fitting, calibrationStart);
            var path = Path.Combine(output, id + ".model.json");
            await File.WriteAllTextAsync(path, ResearchJson.Encode(model));
            var restored = ResearchJson.Decode<PointReturnModel>(await File.ReadAllTextAsync(path));
            var scores = PointReturnAdapter.Predict(restored, test);
            for (var index = 0; index < test.Length; index++)
            {
                await predictions.WriteLineAsync(ResearchJson.Encode(new { test[index].Symbol, test[index].AsOf, fold = id, score = scores[index] }));
            }
            await predictions.FlushAsync();
            evidence.Add(new { fold = id, fittingRows = fitting.Length, testRows = test.Length, model.Id, model.TrainingSha256, model.TrainingKnowledgeThrough,
                calibrationLabelsUsed = false, model.TargetId });
            await File.WriteAllTextAsync(Path.Combine(output, "folds.json"), ResearchJson.Encode(evidence));
            Console.WriteLine(id + " point-return model fitted and reloaded");
        }
        await File.WriteAllTextAsync(Path.Combine(output, "completed.json"), ResearchJson.Encode(new { modelFits = evidence.Count, completedAt = DateTimeOffset.UtcNow }));
    }
}
