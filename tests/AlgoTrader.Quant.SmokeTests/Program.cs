using System;
using System.Linq;
using System.Threading.Tasks;
using AlgoTrader.Quant;
using AlgoTrader.Trading;

namespace AlgoTrader.Quant.SmokeTests;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
        {
            static void Near(double actual, double expected, double eps, string name)
            {
                if (Math.Abs(actual - expected) > eps)
                    throw new Exception($"{name}: expected {expected}, got {actual}");
                Console.WriteLine($"PASS {name}");
            }

            var call = BlackScholes.Evaluate(true, 100, 100, 1, 0.05, 0.2);
            Near(call.Price, 10.4506, 0.002, "BS call price");

            var put = BlackScholes.Evaluate(false, 100, 100, 1, 0.05, 0.2);
            Near(call.Price - put.Price, 100 - 100 * Math.Exp(-0.05), 1e-6, "Put-call parity");

            Near(BlackScholes.ImpliedVolatility(true, call.Price, 100, 100, 1, 0.05), 0.2, 1e-6, "Implied volatility");

            var market = new[] { .01, -.02, .03, -.01, .02, .04 };
            var asset = market.Select(x => .002 + 1.5 * x).ToArray();
            var capm = Capm.Fit(asset, market, .02);
            Near(capm.Beta, 1.5, 1e-10, "CAPM beta");

            var cov = new double[,] { { .04, .01 }, { .01, .09 } };
            var p = Markowitz.Optimize(new[] { .08, .12 }, cov, 3);
            Near(p.Weights.Sum(), 1, 1e-9, "Markowitz sum to one");
            if (p.Weights.Any(x => x < 0))
                throw new Exception("Negative portfolio weight");
            Console.WriteLine("PASS Markowitz long-only");

            var eventStudy = EventStudy.Evaluate(new[] { .02, .01, .03 }, new[] { .01, .01, .01 });
            Near(eventStudy.CumulativeAbnormalReturn, .03, 1e-10, "Event study CAR");

            var start = new DateTime(2025, 1, 1);
            var bars = Enumerable.Range(0, 120).Select(i =>
            {
                var open = 100 + i * .2;
                return new DailyBar(start.AddDays(i), open, open + 2, open - 2, open + 1, 10000);
            }).ToArray();

            var backtest = Backtester.Run(bars, new MovingAverageCross(5, 20));
            if (backtest.FinalEquity <= 0 || backtest.EquityCurve.Count != bars.Length)
                throw new Exception("Backtest invalid");
            Console.WriteLine("PASS Backtest chronological execution");

            Console.WriteLine("ALL QUANT SMOKE TESTS PASSED");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }
}
