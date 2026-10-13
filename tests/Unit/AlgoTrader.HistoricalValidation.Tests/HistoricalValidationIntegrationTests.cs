using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AlgoTrader.Prediction;
using NUnit.Framework;

namespace AlgoTrader.HistoricalValidation.Tests;

public class HistoricalValidationIntegrationTests
{
    [Test]
    public void SyntheticHistoricalValidationRuns()
    {
        var now = new DateTimeOffset(2018, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var decisions = new List<HistoricalDecision>();
        var signals = new List<HistoricalSignal>();

        for (int i = 0; i < 360; i++)
        {
            var t = now.AddDays(i * 3);
            var feature = i % 7 / 7.0;
            var outcome = i % 7 >= 4;

            decisions.Add(new($"d{i}", "scenario", "armed-conflict", t, t.AddDays(2), outcome, outcome ? -.02 : 0, new[] { "tension" }, new[] { feature }));
            signals.Add(new($"s{i}", "scenario", t.AddHours(-1), "tension", feature, "https://example.org/historical", t.AddHours(-2)));
        }

        var prices = Enumerable.Range(0, 1200).Select(i => new HistoricalPrice("TEST", now.AddDays(i), 100 + i * .05)).ToArray();
        var report = AlgoTrader.Prediction.HistoricalValidation.Run("armed-conflict", decisions, signals, prices);

        Assert.That(report.Folds.Length, Is.GreaterThan(0));
        Assert.That(report.Folds.All(f => f.TrainingCount >= 30 && f.TestCount > 0));
    }
}
