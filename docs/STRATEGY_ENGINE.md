# Multi-Strategy Engine — AlgoTrader v3

## Purpose

A strategy proposes target portfolio weights. It does not submit orders. The coordinator aggregates target weights under per-asset and total exposure caps. The backtester simulates fills at the next session open, charges commission/slippage and tracks portfolio equity. No live brokerage connection is included.

## Projects

- `src/AlgoTrader.Trading/StrategyEngine.cs`: strategy registry, built-in strategies, coordinator, multi-asset backtester.
- `tests/AlgoTrader.Strategy.SmokeTests`: executable numerical and behavioral checks.
- `src/AlgoTrader.Host/Program.cs`: `/api/strategies`, `/api/strategies/evaluate`, `/api/strategies/backtest`.

## Run

```powershell
dotnet restore AlgoTrader.sln
dotnet build AlgoTrader.sln
dotnet run --project tests/AlgoTrader.Strategy.SmokeTests
dotnet run --project src/AlgoTrader.Host
```

## Portfolio evaluation example

POST `/api/strategies/evaluate` with JSON:

```json
{
  "snapshot": {
    "asOf": "2026-10-09T00:00:00",
    "history": {
      "AAA": [
        {"date":"2026-10-08T00:00:00","open":100,"high":102,"low":99,"close":101,"volume":1000},
        {"date":"2026-10-09T00:00:00","open":101,"high":104,"low":100,"close":103,"volume":1100}
      ]
    },
    "eventRisk": {"AAA":0.1}
  },
  "settings": {
    "allocations": [{"strategyId":"event-defensive","capitalWeight":1,"enabled":true}],
    "maxAssetWeight":0.8,
    "maxGrossExposure":1
  }
}
```

The built-in SMA and momentum strategies need longer histories (50 and 64 observations by default). Add strategies with `StrategyRegistry.Register("id", () => new MyStrategy())`, implementing `IPortfolioStrategy`. Registration is explicit: external DLL auto-loading is intentionally excluded for safety.

## Strategy semantics

- **Momentum:** equally weights assets with positive lookback return.
- **SMA:** equally weights assets whose fast moving average exceeds their slow average.
- **Event defensive:** maps externally supplied calibrated event-risk probabilities to long-only exposure. It does not itself forecast events, and it is currently stateless; persistent hysteresis is a future extension.
- **Coordinator:** capital-weighted blending, per-asset caps, gross exposure cap; unallocated capital remains cash.
- **Backtester:** aligned daily sessions, next-open fills, fractional units, long-only, proportional buy scaling when cash is insufficient, fees/slippage, portfolio drawdown stop. The stop is evaluated from marked equity and at the next available open; it cannot guarantee a maximum loss.

## Limitations and validation requirements

- Daily synchronized bars only; no exchange-calendar synchronization, splits, dividends, FX, taxes, borrowing or market microstructure.
- Slippage is modeled as a fee-equivalent cost, not a distinct worse fill price.
- Event risk history must be genuinely point-in-time; backtests do not independently validate when probabilities became known.
- API endpoints are local development examples and lack authentication/rate limits. Do not expose them publicly without authentication and request-size limits.
- This implementation has not been compiled in the authoring environment because the .NET SDK is unavailable. Run the included smoke tests and validate independently before relying on results.
