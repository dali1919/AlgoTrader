using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using AlgoTrader.Application.Ports;
using AlgoTrader.HistoricalIntelligence;
using AlgoTrader.Infrastructure;
using Microsoft.Data.Sqlite;

namespace AlgoTrader.HostV6;

public static class HistoricalPredictionEngine
{
    // Ex-post event impact analogues; NOT an estimate of the probability that a future event occurs.
    // All outcome windows must have closed strictly before the requested as-of instant.
    public static async Task<ScenarioPrediction> PredictAsync(IHistoricalStore store, PredictionRequest request, CancellationToken cancellationToken)
    {
        if (request.HorizonBars < 1 || request.HorizonBars > 60 || request.MinimumSamples < 3 || request.MinimumSamples > 1000)
        {
            throw new ArgumentException("Invalid horizon or sample threshold");
        }

        var asOf = request.AsOf ?? DateTimeOffset.UtcNow;
        if (asOf > DateTimeOffset.UtcNow.AddMinutes(1))
        {
            throw new ArgumentException("Future as-of is not supported");
        }

        var events = (await store.EventsAsync(asOf, cancellationToken)).Where(e => e.Category.Equals(request.EventCategory, StringComparison.OrdinalIgnoreCase)).ToArray();
        var a = await store.BarsAsync(request.Symbol.ToUpperInvariant(), asOf, cancellationToken);
        var b = await store.BarsAsync(request.BenchmarkSymbol.ToUpperInvariant(), asOf, cancellationToken);
        var observations = new List<(string EventId, double Return)>();
        foreach (var ev in events)
        {
            var impacts = HistoricalAnalytics.CalculateImpacts(ev, a, b, [request.HorizonBars]);
            foreach (var impact in impacts.Where(i => i.To < asOf))
            {
                observations.Add((ev.Id, impact.AbnormalReturn));
            }
        }

        if (observations.Count < request.MinimumSamples)
        {
            throw new InvalidOperationException($"Insufficient independent event observations: {observations.Count}, minimum {request.MinimumSamples}. Import more historical events and bars; do not fabricate forecasts.");
        }

        var sorted = observations.Select(x => x.Return).Order().ToArray();
        static double Percentile(double[] data, double p)
        {
            var position = p * (data.Length - 1);
            var lo = (int)Math.Floor(position);
            var hi = (int)Math.Ceiling(position);
            return data[lo] + (data[hi] - data[lo]) * (position - lo);
        }

        var mean = sorted.Average();
        return new(request.Symbol, request.EventCategory, request.HorizonBars, sorted.Length, mean, Percentile(sorted, .5), Percentile(sorted, .05), Percentile(sorted, .95), sorted.Count(x => x < 0) / (double)sorted.Length, mean, sorted, observations.Select(x => x.EventId).ToArray(), "Descriptive conditional historical analogs, not calibrated future-event probabilities or investment advice. Event selection bias, confounding and nonstationarity apply.");
    }
}
