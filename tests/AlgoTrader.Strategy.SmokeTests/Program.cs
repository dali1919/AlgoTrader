using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AlgoTrader.Trading;

namespace AlgoTrader.Strategy.SmokeTests;

internal static class Program
{
    private static async Task<int> Main()
    {
        try
        {
            static void Check(bool ok, string label)
            {
                if (!ok)
                    throw new Exception("FAILED: " + label);
                Console.WriteLine("PASS " + label);
            }

            var registry = StrategyRegistry.BuiltIn();
            Check(registry.List().Count == 3, "registry discovery");

            var dates = Enumerable.Range(0, 100).Select(i => new DateTime(2025, 1, 1).AddDays(i)).ToArray();
            IReadOnlyList<DailyBar> Bars(double start, double step) =>
                dates.Select((d, i) => { var p = start + i * step; return new DailyBar(d, p, p, p, p, 1000); }).ToArray();

            var a = Bars(100, 1);
            var b = Bars(100, -0.2);
            var market = new Dictionary<string, IReadOnlyList<DailyBar>> { ["AAA"] = a, ["BBB"] = b };
            var snapshot = new StrategySnapshot(dates[^1], market, new Dictionary<string, double> { ["AAA"] = .95, ["BBB"] = .1 });

            var config = new StrategyEngineSettings(new[] { new StrategyAllocation("momentum", .5), new StrategyAllocation("event-defensive", .5) }, .6, .9);
            var coordinator = new PortfolioCoordinator(registry);
            var result = coordinator.Evaluate(snapshot, config);

            Check(result.Targets["AAA"] <= .60000001 && result.Targets.Values.Sum() <= .90000001, "risk caps");
            Check(result.CashWeight >= 0, "cash weight");
            Check(registry.Create("event-defensive").Evaluate(snapshot).Targets.All(x => x.TargetWeight >= 0), "long only");

            var bt = MultiAssetBacktester.Run(market, coordinator, config);
            Check(bt.EquityCurve.Count == dates.Length && double.IsFinite(bt.FinalEquity), "multi-asset backtest");
            Check(bt.Trades.All(x => x.Quantity > 0 && x.Cost >= 0), "valid fills");

            var none = coordinator.Evaluate(snapshot, new StrategyEngineSettings(new[] { new StrategyAllocation("momentum", 0, false) }));
            Check(none.CashWeight == 1, "disabled strategy leaves cash");

            try
            {
                coordinator.Evaluate(snapshot, new StrategyEngineSettings(new[] { new StrategyAllocation("momentum", .8), new StrategyAllocation("sma", .8) }));
                throw new Exception("FAILED: reject leverage");
            }
            catch (ArgumentException)
            {
                Console.WriteLine("PASS reject leverage");
            }

            Console.WriteLine("Strategy smoke tests passed.");

            var machine = new EventDrivenStateMachine();
            var start = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
            var defensive = machine.Advance("AAA", null, .9, start);
            Check(defensive.Phase == PositionPhase.Defensive && defensive.TargetExposure == 0, "event defensive state");
            var waiting = machine.Advance("AAA", defensive, .5, start.AddDays(1));
            Check(waiting.Phase == PositionPhase.Defensive, "hysteresis prevents premature reentry");
            var reentering = machine.Advance("AAA", waiting, .2, start.AddDays(2));
            Check(reentering.Phase == PositionPhase.Reentry && reentering.TargetExposure == .25, "progressive reentry");

            var broker = new PaperTradingBroker(1000, _ => 100);
            var bought = await broker.SubmitAsync(new BrokerOrder("order1", "AAA", "BUY", 3));
            Check(broker.Cash == 700 && broker.Positions["AAA"] == 3, "paper buy and balance");
            var replay = await broker.SubmitAsync(new BrokerOrder("order1", "AAA", "BUY", 3));
            Check(replay == bought && broker.Positions["AAA"] == 3, "paper order idempotency");
            await broker.SubmitAsync(new BrokerOrder("order2", "AAA", "SELL", 2));
            Check(broker.Cash == 900 && broker.Positions["AAA"] == 1, "paper sell");

            try
            {
                await new DisabledLiveBroker().SubmitAsync(new BrokerOrder("live", "AAA", "BUY", 1));
                throw new Exception("FAILED: live disabled");
            }
            catch (NotSupportedException)
            {
                Console.WriteLine("PASS live disabled");
            }

            var tempDb = Path.Combine(Path.GetTempPath(), "algotrader-v4-" + Guid.NewGuid().ToString("N") + ".db");
            try
            {
                var cs = "Data Source=" + tempDb;
                var store = new StrategyConfigurationStore(cs);
                await store.InitializeAsync();
                await store.SaveAsync("test", config);
                var restored = await store.LoadAsync("test");
                Check(restored?.Settings.Allocations.Count == 2, "persistent strategy configuration");
                var states = new PositionStateStore(cs);
                await states.InitializeAsync();
                await states.SaveAsync("demo", defensive);
                Check((await states.LoadAsync("demo", "AAA"))?.Phase == PositionPhase.Defensive, "persistent position state");
            }
            finally
            {
                if (File.Exists(tempDb))
                    File.Delete(tempDb);
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("ERROR: " + ex.Message);
            return 1;
        }
    }
}
