using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AlgoTrader.Prediction;

namespace AlgoTrader.DiscoveryLearning.SmokeTests;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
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
            if (report.PhaseA.Cases.Length == 0) throw new Exception("Phase A failed to find anomalies");
            if (report.Validation.Count == 0) throw new Exception("Phase B failed to score holdouts");
            if (report.PhaseB.Any(p => p.ModelCutoff > p.AsOf)) throw new Exception("Model from future used");
            if (report.PhaseB.Any(p => p.EvidenceIds.Any(id => docs.Single(d => d.Id == id).FirstSeenAt > p.AsOf)))
                throw new Exception("Future document leaked into forecast");
            if (report.PhaseB.Any(p => p.Probability < 0 || p.Probability > 1)) throw new Exception("Invalid probability");

            var futureDocs = docs.Append(new ResearchDocument("future", "https://archive.example.org/future",
                start.AddDays(650), start.AddDays(650), "secret signal", "archive.example.org"));
            var futureReport = DiscoveryLearningPipeline.Run(bars, futureDocs, start.AddDays(599), options);
            if (!futureReport.PhaseB.Select(p => p.Probability).SequenceEqual(report.PhaseB.Select(p => p.Probability)))
                throw new Exception("Future evidence affected the backtest");

            try
            {
                DiscoveryLearningPipeline.Run(bars, docs, start.AddDays(599), options with { MaxAssets = 501 });
                throw new Exception("Asset limit failed");
            }
            catch (ArgumentOutOfRangeException)
            {
            }

            if (report.Comparisons?.Length != 3 || report.Comparisons.Any(c => c.Validation.Count != report.Validation.Count))
                throw new Exception("Model comparison folds differ");

            var freeze = start.AddDays(400);
            var frozen = DiscoveryLearningPipeline.Run(bars, docs, start.AddDays(599), options with { FrozenTrainingCutoff = freeze });
            if (frozen.PhaseB.Length == 0 || frozen.PhaseB.Any(p => p.ModelCutoff != freeze || p.AsOf <= freeze))
                throw new Exception("Frozen holdout retrained");

            Console.WriteLine($"Synthetic phase A/B checks passed: {report.PhaseA.Cases.Length} shocks, {report.Validation.Count} holdout predictions.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }
}

