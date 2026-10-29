using System.Text.Json;
using AlgoTrader.Technical.ML;
using NativeWalkForward;
using NUnit.Framework;

namespace NativeWalkForwardTests;

public sealed class StudyTests
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task RunAsync_UnsupportedOrUnmaturedCell_RecordsRefusalWithoutInventingModel(bool unmatured)
    {
        var root = Path.Combine(Path.GetTempPath(), "NativeWalkForwardTests", Guid.NewGuid().ToString("N"));
        var output = Path.Combine(root, "study");
        Directory.CreateDirectory(root);
        var start = new DateTimeOffset(2020, 1, 1, 20, 0, 0, TimeSpan.Zero);
        var bars = Enumerable.Range(0, unmatured ? 250 : 2400).Select(index =>
        {
            var at = start.AddDays(index);
            return new TechnicalMlBar(DateOnly.FromDateTime(at.UtcDateTime), at, 100, 101, 99, 100, 1000, false);
        }).ToArray();
        var settings = new WalkForwardSettings("test", ["A"],
            new(unmatured ? 2020 : 2025, unmatured ? 8 : 1, 1, 0, 0, 0, TimeSpan.Zero),
            new(unmatured ? 2020 : 2025, unmatured ? 10 : 4, 1, 0, 0, 0, TimeSpan.Zero),
            3, 2, ["LogisticRegression"], [new("Test", unmatured ? 252 : 5, [-.03, -.01, .01, .03], 20)]);
        try
        {
            await WalkForwardStudy.RunAsync(settings, [new("A", "SplitAdjustedOHLCNoDividends", bars)], "synthetic-test-only", output);

            var cells = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(output, "cells.json"))).RootElement;
            Assert.That(cells.GetArrayLength(), Is.EqualTo(1));
            Assert.That(cells[0].GetProperty("status").GetString(), Is.EqualTo(unmatured ? "NoMatureLabels" : "InsufficientClassSupport"));
            Assert.That(Directory.GetFiles(output, "*.model.json"), Is.Empty);
            Assert.That(await File.ReadAllTextAsync(Path.Combine(output, "observations.jsonl")), Is.Empty);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
