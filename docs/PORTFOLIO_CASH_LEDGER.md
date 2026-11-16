# Source-bound portfolio cash ledger

A price-only forward target does not measure a funded portfolio when a dividend, split or security substitution occurs during the holding period. The offline `scripts/portfolio-cash-ledger.py` evaluates one previously selected long-only cohort, retaining every daily position, cash balance, receivable and actual-notional cost. It never fits a model, selects a winner, issues a prospective forecast, or sends an order.

## Run

```sh
python scripts/portfolio-cash-ledger.py qualified-cohort.json new-result.json
python -m unittest discover -s scripts/tests -p 'test_portfolio_cash_ledger.py'
```

The input is a JSON object containing:

- `temporalMode`: explicitly `HistoricalReconstruction`. This path refuses `StrictObservedAsOf`; a retained current snapshot is not a strict vintage.
- `priceBasis`: `Raw` or explicitly `RawNominalEquivalentReconstruction`. Dividend-adjusted closes are refused. Derived nominal prices require separately reviewed factors and source lineage; the marker does not qualify them automatically.
- `currency`: USD; positive `capital`; nonnegative `costBps` below 10,000.
- `decisionDate`, next-session `entryDate`, `exitDate`, and the complete ordered trading `sessions`. If specified, `holdingSessions` must match the calendar interval exactly. There is no silent horizon shortening.
- Unique `holdings`, selected before their outcomes. The caller must enforce the registered universe, breadth, ranking, tie-break and selection rules. This valuation leaf does not declare campaign admission.
- `prices[symbol]`: one positive finite `open` and `close` for every holding session. No missing trading-day price is filled. High/low are not execution inputs.
- `qualification[symbol]`: explicit `prices`, `distributions`, `continuity` booleans, a stable `securityId`, and source IDs. All three qualifications must be true for every held member; a failed member rejects the entire requested portfolio. Review scope remains the caller's responsibility, not an inference from absence of events.
- `actions`: unique IDs, held symbol, dated `CashDividend` with nonnegative contemporaneous-share `amount` and exact `payDate`; positive-ratio `Split`; or positive-ratio `Continuity` with explicit predecessor and successor security IDs. Unsupported events, ambiguous quantity changes, duplicate cash terms and unbound sources are rejected.
- `sources`: original file IDs, relative paths and SHA-256 values. The loader verifies every byte source and refuses duplicate IDs, escaping paths, absent originals or mismatched hashes. Qualifications and events can reference only registered sources.

The complete original input and executing script are SHA-bound in the result. Existing result files are never overwritten. A source qualification assertion is not a digital signature or an independent certification; retain its producer, reviewed evidence and exact limitations.

## Financial convention

The capital is allocated equally over the supplied holdings using fractional shares. Purchase notional is `allocation / (1 + cost)`, so fees are financed without borrowing. Sale costs apply to actual proceeds at the registered exit close. No target return or pre-deducted target cost enters the calculation.

A cash dividend belongs to positions held immediately before its ex-date. Entry at that ex-date's open receives no dividend; exit at its close retains the right. The right becomes a receivable on the ex-date and cash on the documented payment date. No reinvestment is assumed. Rights surviving liquidation remain visible until payment, without manufacturing cash at exit.

Cash amounts are per pre-event share if cash and a quantity event share a date. Quantity changes occur before the day's trading. A continuity action must match the actual predecessor and replaces the security ID without inventing cash. An event label in a vendor's adjustment feed is not sufficient proof of a legal split or holder right.

The journal covers every calendar date from entry through final payment. Closed-market dates explicitly retain the last known holding-session close, with `MarketClosedPreviousClose` and its `valuationSession`; this is not a filled missing exchange-session price. After liquidation, valuation is cash plus surviving receivables. Final settlement must reconcile to exit NAV. Gross dividends, no tax, cash interest, liquidity constraints or observed broker fills are included. Costs remain declared assumptions unless separately measured.

Do not substitute this for `GrossReinvestmentSeries`: that host function builds an asset index reinvesting at the ex-date close. A funded, non-reinvesting portfolio has different quantities, cash timing and costs.

## Retained-data execution, 16 November 2026

The reconstruction dossier fixes the previous APF1 iteration's forecasts, selections and four already-breadth-eligible decisions: 2022-04-04, 2023-04-05, 2024-01-05 and 2026-04-13. It does not treat the expanded PR #74 data as predictions from already frozen models. The other 41 of 45 scheduled decisions retain their insufficient-breadth disposition. The 20-name threshold is unchanged.

- 81 issuer/cohort windows, 5,103 holding-session observations, primary/reference OHLC agreement after explicit split-basis reconstruction; original source bytes unchanged.
- 74 publisher-corroborated candidate cash events, including an entry-ex-date right not owned by the simulated portfolio. Amounts use issuer precision, not rounded reference-feed values. Zero-right cases retain explicit publisher policy/suspension or out-of-window declaration evidence plus the full reference event feed.
- WMT's documented 3-for-1 event resolves its 2024 holding quantities. CCL's SEC-filed 1-for-1 continuity and CUSIP mapping resolves the 2026 holding exit. This does not admit new post-event model decisions or change old missing predictive labels.
- Forty CLI executions: T, F, C, frozen best standalone and equal-weight benchmark, four cohorts, 10/20 bps per transaction. All complete; no held member or missing outcome is replaced.
- Independent scalar verification checks all 3,804 daily states, 32,194 position states and 1,230 transactions. Maximum scalar reconciliation difference is below 1e-8 USD. Original source hashes and frozen prediction bytes are preserved.

Net cohort returns at 10 bps per purchase/sale, gross cash dividends:

| Decision | Technical | Fundamental | Combined | Equal-weight |
|---|---:|---:|---:|---:|
| 2022-04-04 | -27.39% | -3.12% | -17.12% | -10.22% |
| 2023-04-05 | 27.78% | 3.95% | 24.13% | 10.10% |
| 2024-01-05 | 13.92% | 6.25% | 5.48% | 9.87% |
| 2026-04-13 | 21.75% | 36.27% | 12.15% | 13.44% |

C beats T in one cohort and the equal-weight benchmark in one cohort; doubling costs preserves these signs. Four disjoint, previously inspected cohorts are not enough to establish repeatability or significance. No gap-skipping CAGR, continuous capital curve, Sharpe/IR, global event-completeness certificate, economic acceptance or prospective validation follows. Current-vintage nominal-equivalent prices are not independently observed raw trade tapes; WDC's later vendor adjustment is only a constant pre-event unit reconstruction here, never a holder entitlement in these windows.

Local TDD includes retained failing financial cases and 22 passing controls, source-byte tampering, unsupported/ambiguous actions, holiday payments, cash rights surviving liquidation, strict-mode refusal, and the complete real-data CLI. Repository CI remains a separate recorded check; no new workflow or relaxed coverage gate is introduced.
