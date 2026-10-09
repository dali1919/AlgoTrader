using System;
using System.Collections.Generic;
using System.Linq;

namespace AlgoTrader.Quant;

public static class EventStudy
{
    public static EventStudyResult Evaluate(IReadOnlyList<double> asset, IReadOnlyList<double> benchmark, double alpha = 0, double beta = 1)
    {
        if (asset.Count != benchmark.Count || asset.Count < 2)
        {
            throw new ArgumentException("Aligned event windows required");
        }

        var a = Enumerable.Range(0, asset.Count).Select(i => asset[i] - (alpha + beta * benchmark[i])).ToArray();
        double sd = Math.Sqrt(Statistics.Variance(a));
        return new(a, a.Sum(), a.Average(), sd < 1e-14 ? 0 : a.Average() / (sd / Math.Sqrt(a.Length)));
    }
}
