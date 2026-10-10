using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using AlgoTrader.Quant;
using AlgoTrader.Infrastructure;
using NUnit.Framework;

namespace AlgoTrader.Industrial.SmokeTests;

public class IndustrialSmokeTests
{
    [Test]
    public async Task IndustrialSmoke_BasicChecks()
    {
        static void Check(bool ok, string name)
        {
            if (!ok)
                throw new Exception("FAIL: " + name);
        }

        var returns = Enumerable.Range(0, 252).Select(i => 0.001 + 0.01 * Math.Sin(i * .27)).ToArray();
        var risk = RiskAnalytics.Evaluate(returns);
        Assert.IsTrue(risk.Observations == 252 && risk.HistoricalVaR >= 0 && risk.HistoricalCVaR >= risk.HistoricalVaR);

        var factors = returns.Select(x => x * .5).ToArray();
        var fit = FactorModel.Fit(returns, new[] { factors });
        Assert.IsTrue(Math.Abs(fit.Betas[0] - 2) < .01 && fit.RSquared > .99);

        var sc = ScenarioAnalytics.Evaluate(new[] { .25, .75 }, new[] { new[] { -.1, .02 }, new[] { .1, .04 } }, new[] { .5, .5 });
        Assert.IsTrue(Math.Abs(sc.ExpectedReturn - .0425) < 1e-8);

        Assert.IsTrue(WalkForward.Generate(200, 100, 20, 5).Count == 4);
        Assert.IsTrue(Garch11.Forecast(returns, .000001, .1, .85).NextVariance > 0);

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
        Assert.IsTrue(bars.Count == 1 && bars[0].Close == 103);

        try { File.Delete(file); } catch { }
    }
}
