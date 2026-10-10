using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AlgoTrader.Prediction;

namespace AlgoTrader.Discovery.SmokeTests;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
        {
            var origin = new DateTimeOffset(2018, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var prices = new List<MarketObservation>();
            double price = 100;

            for (int i = 0; i < 360; i++)
            {
                price *= Math.Exp(i == 200 ? -0.20 : (i % 2 == 0 ? 0.002 : -0.001));
                prices.Add(new("TEST", origin.AddDays(i), price));
            }

            var evidence = Enumerable.Range(0, 50).Select(i =>
                new DiscoveryEvidenceObservation($"e{i}", origin.AddDays(i * 5), origin.AddDays(i * 5), "https://example.org/evidence", "generic-signal", 1)).ToArray();

            var report = UnsupervisedMarketDiscovery.Analyze(prices, evidence, origin.AddDays(359));
            if (report.Assets != 1 || !report.Shocks.Any(s => s.At == origin.AddDays(200)))
                throw new Exception("Unsupervised shock detection failed");

            try
            {
                UnsupervisedMarketDiscovery.Analyze(prices, evidence, origin.AddDays(359), new DiscoverySettings(MaxAssets: 501));
                throw new Exception("Asset cap not enforced");
            }
            catch (ArgumentOutOfRangeException)
            {
            }

            try
            {
                UnsupervisedMarketDiscovery.Analyze(prices, new[] { new DiscoveryEvidenceObservation("future", origin.AddDays(5), origin.AddDays(4), "https://example.org", "x", 1) }, origin.AddDays(359));
                throw new Exception("Provenance guard failed");
            }
            catch (ArgumentException)
            {
            }

            Console.WriteLine("Discovery smoke assertions passed (synthetic data only).");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }
}
