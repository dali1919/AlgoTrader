using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AlgoTrader.Prediction;

namespace AlgoTrader.Prediction.SmokeTests;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
        {
            var start = new DateTimeOffset(2015, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var rows = Enumerable.Range(0, 240).Select(i =>
            {
                var asOf = start.AddDays(i * 7);
                var x = (i % 17 - 8) / 8.0;
                var outcome = x > 0.05;
                return new EventFeatureRow($"event-{i}", asOf, asOf.AddDays(2), "policy", new[] { x, Math.Sin(i / 10.0) }, outcome, outcome ? -0.012 : null);
            }).ToArray();

            var model = EventProbabilityTrainer.Train("policy", rows, start.AddDays(239 * 7 + 3), new TrainingOptions(MinimumSamples: 40));
            if (model.TrainSamples < 100 || model.ValidationSamples < 20) throw new Exception("Train/test split failed");

            var high = EventProbabilityTrainer.Forecast(model, model.TrainingCutoff.AddDays(1), new[] { 0.9, 0.0 });
            var low = EventProbabilityTrainer.Forecast(model, model.TrainingCutoff.AddDays(1), new[] { -0.9, 0.0 });
            if (high.Probability <= low.Probability) throw new Exception("Monotonicity failed");

            try { EventProbabilityTrainer.Forecast(model, start, new[] { 0.0, 0.0 }); throw new Exception("Leakage guard missing"); }
            catch (InvalidOperationException) { }

            var evidence = new[] { new EvidenceObservation("doc1", "https://www.federalreserve.gov/a", "Rates increased", "rates", "up", start, true, "h1"), new EvidenceObservation("doc2", "https://www.ecb.europa.eu/b", "Rates increased", "rates", "up", start, false, "h2") };
            var texts = new Dictionary<string, string> { { "doc1", "Rates increased" }, { "doc2", "Rates increased" } };
            if (!EvidenceVerifier.Assess("rates", evidence, texts, start).Verified) throw new Exception("Evidence check failed");

            Console.WriteLine($"PASS: model={model.Id} train={model.TrainSamples} validation={model.ValidationSamples} brier={model.ValidationBrier:F4} high={high.Probability:F3} low={low.Probability:F3}");

            foreach (var invalid in new[] { double.NaN, double.PositiveInfinity, -0.1, 1.1 })
            {
                try { EventProbabilityTrainer.Evaluate(new[] { true }, new[] { 0.5 }, invalid); throw new Exception("Invalid baseline accepted"); }
                catch (ArgumentException) { }
            }

            try { EventProbabilityTrainer.Train("policy", rows, model.TrainingCutoff, new TrainingOptions(LearningRate: double.NaN)); throw new Exception("NaN learning rate accepted"); }
            catch (ArgumentOutOfRangeException) { }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }
}
