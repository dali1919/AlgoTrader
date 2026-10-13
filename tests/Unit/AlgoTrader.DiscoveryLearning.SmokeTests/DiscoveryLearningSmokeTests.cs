using System;
using System.Collections.Generic;
using System.Linq;
using AlgoTrader.Prediction;
using NUnit.Framework;

namespace AlgoTrader.DiscoveryLearning.SmokeTests;

public class DiscoveryLearningSmokeTests
{
    [Test]
    public void DiscoveryLearning_SyntheticPhaseAAndB()
    {
        var start = new DateTimeOffset(2017, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var bars = new List<MarketObservation>();
        var docs = new List<ResearchDocument>();

        foreach (var symbol in new[] { "ALPHA", "BETA" })
        {
            double price = 100;
            for (int i = 0; i < 600; i++)
            {
                var ret = (i % 3 - 1) * 0.003 + (i % 71 == 0 ? -0.12 : 0);
                price *= Math.Exp(ret);
                bars.Add(new(symbol, start.AddDays(i), price));
            }
        }

        for (int i = 0; i < 300; i++)
        {
            var date = start.AddDays(i * 2);
            docs.Add(new($"d{i}", $"https://archive.example.org/{i}", date, date.AddHours(1),
                i % 5 == 0 ? "tension logistics shortage escalation" : "routine earnings guidance activity",
                "archive.example.org", i % 2 == 0));
        }

        var options = new LearningSettings(MinimumTrainingRows: 60, StepDays: 20, MinimumTestRows: 10);
        var report = DiscoveryLearningPipeline.Run(bars, docs, start.AddDays(599), options);
        Assert.That(report.PhaseA.Cases.Length, Is.GreaterThan(0));
        Assert.That(report.Validation.Count, Is.GreaterThan(0));
        Assert.That(report.PhaseB.All(p => p.ModelCutoff <= p.AsOf));
        Assert.That(report.PhaseB.All(p => p.Probability >= 0 && p.Probability <= 1));

        var futureDocs = docs.Append(new ResearchDocument("future", "https://archive.example.org/future",
            start.AddDays(650), start.AddDays(650), "secret signal", "archive.example.org"));
        var futureReport = DiscoveryLearningPipeline.Run(bars, futureDocs, start.AddDays(599), options);
        Assert.That(futureReport.PhaseB.Select(p => p.Probability), Is.EquivalentTo(report.PhaseB.Select(p => p.Probability)));

        Assert.Throws<ArgumentOutOfRangeException>(() => DiscoveryLearningPipeline.Run(bars, docs, start.AddDays(599), options with { MaxAssets = 501 }));

        Assert.That(report.Comparisons?.Length, Is.EqualTo(3));
        Assert.That(report.PhaseB.Length, Is.GreaterThan(0));

        var freeze = start.AddDays(400);
        var frozen = DiscoveryLearningPipeline.Run(bars, docs, start.AddDays(599), options with { FrozenTrainingCutoff = freeze });
        Assert.That(frozen.PhaseB.Length, Is.GreaterThan(0));
        Assert.That(frozen.PhaseB.All(p => p.ModelCutoff == freeze));
    }
}
