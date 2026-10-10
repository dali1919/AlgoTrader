using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using AlgoTrader.Quant;
using AlgoTrader.Infrastructure;

namespace AlgoTrader.Industrial.SmokeTests;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
        {
            static void Check(bool ok, string name)
            {
                if (!ok)
                    throw new Exception("FAIL: " + name);
                Console.WriteLine("PASS " + name);
            }

            var returns = Enumerable.Range(0, 252).Select(i => 0.001 + 0.01 * Math.Sin(i * .27)).ToArray();
            var risk = RiskAnalytics.Evaluate(returns);
            Check(risk.Observations == 252 && risk.HistoricalVaR >= 0 && risk.HistoricalCVaR >= risk.HistoricalVaR, "VaR/CVaR");

            var factors = returns.Select(x => x * .5).ToArray();
            var fit = FactorModel.Fit(returns, new[] { factors });
            Check(Math.Abs(fit.Betas[0] - 2) < .01 && fit.RSquared > .99, "Factor OLS");

            var sc = ScenarioAnalytics.Evaluate(new[] { .25, .75 }, new[] { new[] { -.1, .02 }, new[] { .1, .04 } }, new[] { .5, .5 });
            Check(Math.Abs(sc.ExpectedReturn - .0425) < 1e-8, "Weighted scenarios");

            Check(WalkForward.Generate(200, 100, 20, 5).Count == 4, "Walk forward");
            Check(Garch11.Forecast(returns, .000001, .1, .85).NextVariance > 0, "GARCH");

            var file = Path.Combine(Path.GetTempPath(), "algtrader-test-" + Guid.NewGuid().ToString("N") + ".db");
            var cs = "Data Source=" + file;
            var options = new DbContextOptionsBuilder<TradingDbContext>().UseSqlite(cs).Options;

            await using (var db = new TradingDbContext(options))
            {
                await db.Database.EnsureCreatedAsync();
            }

            var repo = new AdoMarketBarRepository(cs, NullLogger<AdoMarketBarRepository>.Instance);
            var t = new DateTimeOffset(2026, 1, 2, 16, 0, 0, TimeSpan.Zero);
            await repo.UpsertAsync(new[] { new MarketBarInput("SPY", t, 100, 103, 99, 102, 5000) }, CancellationToken.None);
            await repo.UpsertAsync(new[] { new MarketBarInput("SPY", t, 100, 104, 99, 103, 6000) }, CancellationToken.None);

            var bars = await repo.ReadAsync("SPY", t.AddDays(-1), t.AddDays(1), 100, CancellationToken.None);
            Check(bars.Count == 1 && bars[0].Close == 103, "ADO.NET upsert idempotent");

            File.Delete(file);

            Console.WriteLine("Industrial smoke tests passed");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }
}
