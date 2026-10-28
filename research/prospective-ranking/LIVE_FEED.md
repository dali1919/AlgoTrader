# Provider capture integration

`scripts/ranking-feed.py` connects the frozen ranking journal to authenticated Twelve Data and Alpaca HTTP sources. This is a research CLI adapter using the project's existing provider credentials and raw-price conventions. It does not change business API routes, .NET storage ownership, model weights or production serving.

## Source contract

| Input | Source and request | Admission boundary |
| --- | --- | --- |
| Primary raw daily OHLC | Twelve Data `/time_series`, `adjust=none`, one series per declared issuer | Symbol, USD, daily interval, New York timezone, finite coherent OHLC and complete session coverage |
| Price corroboration | Alpaca `/v2/stocks/bars`, `feed=sip`, `adjustment=raw`, `asof=-`, USD | All four prices must agree within `0.01 + 0.0001 * abs(primary)` on every requested session |
| Calendar | Alpaca paper/live Trading API `/v2/calendar` | Explicit New York open/close, holidays, early closes and DST; frozen calendar revisions block refresh |
| Actions and cash | Alpaca `/v1/corporate-actions`, all types, `data_quality=all`, full pagination | Cash uses ex-date; missing fields, unrecognized identities or ambiguous entitlements block qualification |

The SIP feed covers a different market scope from IEX. A SIP access denial blocks corroboration; the collector never silently changes to IEX or buys a subscription. Exact access and completeness must be tested with the user's account. A failed Twelve Data issuer remains explicitly absent; no fallback provider changes its basis automatically. Other issuers can still reach the journal's declared support gate. An empty or forbidden global action/reference response cannot produce a receipt.

The corporate-action endpoint filters process dates rather than ex dates. Requests therefore cover 1970 through the fixed calendar end, and normalization assigns dated records to their ex/effective session. Name changes and worthless removals use supplied process date if no effective date is present and remain unsupported actions. Incomplete records and unmapped action identities stop the capture, even when this is conservative. Vendor absence/delay is not proof that no action occurred. Cash due-bill cases, foreign currency and simultaneous actions require separate review. Split ratios are parsed but **never automatically certified**: `actionVerified=false` preserves the journal's conservative behavior. This integration has no manual split approval shortcut.

This is conditional live-source checking, not independent exchange/vendor truth or a new global certificate. The retained-research price tolerance does not establish that arbitrary live account data will pass. Price discrepancies can leave fewer than fifteen usable names. Every failed issuer remains visible in the receipt, and every unresolved member after issuance remains in its cohort.

## Captures, temporal integrity and replay

Each capture directory retains original successful response bytes, safe request parameters, UTC receive times, request failures without secret-bearing messages, exact query/adjustment settings, policy, manifest, normalized snapshot, source-linked receipt and original calendar. SHA-256 checks and deterministic replay validate raw bytes, pagination completion, request settings and derived outputs before the journal receives them. A standalone hash or caller-edited Boolean is insufficient for this integrated path.

New bars and changed economic fields receive the actual collection-completion timestamp, conservatively bounding availability. Unchanged normalized economic prefixes retain first-observation times through a hash-bound copy of the previous snapshot, avoiding invented new observation dates on every refresh. This is locally recorded availability, not proof of historical ingestion before the initial collection. Raw vendor revisions are retained; changed known economic prefixes trigger the journal's revision incident policy. Prior snapshot first-seen metadata is locally trusted; there is no external timestamp authority or malicious-writer resistance.

The collector uses bounded requests (80 HTTP attempts), up to 32 pages per global source, three transient HTTP attempts and 30-second timeouts. Twelve Data requests share an eight-request/61-second in-process limiter. Use one installation writer per credential budget; other applications can consume the same provider allowance. Cross-process quota coordination across installations is not implemented. Errors are redacted; credential-bearing response bodies are rejected. Failed global qualification retains raw evidence and a failure record without a usable receipt. A process crash fails closed; inspect locks and partial outputs before recovery.

`initialize` and `capture` are serialized with an installation lock, while the journal retains its own append lock. Changing the fixed calendar or implementation requires explicit migration/re-registration. Installation updates replace only a small latest-capture pointer; old captures and journal events remain retained. Do not manually discard a failed capture to conceal a data incident. A failed bootstrap directory remains an audit record; inspect it and use a new root when retrying initialization.

## Local setup (PowerShell)

Use Python 3.12 and the repository root. Set `TWELVEDATA_API_KEY`, `ALPACA_API_KEY_ID` and `ALPACA_API_SECRET_KEY` privately in the local process/user environment. Do not put secrets in command arguments, logs or Git. The `--environment` option selects which Alpaca calendar account host matches the supplied credentials; it places no orders.

```powershell
python scripts/ranking-feed.py preflight --environment paper
$revision = git rev-parse HEAD
python scripts/ranking-feed.py initialize --root research-results/ranking-live-001 `
  --calendar-start 2025-01-01 --calendar-end 2028-12-31 `
  --environment paper --source-commit $revision
```

Preflight checks credential presence only and makes no request; it does not verify account entitlements. Initialization requires at least 253 captured sessions for fifteen action-eligible names across six sectors, and only then registers the frozen journal at actual UTC time. It must run before the first intended monthly cutoff. Choose dates covering at least 253 past sessions and future maturity sessions. The initial development run lacked credentials; the authenticated validation below supersedes that status.

At the last exchange session of each month, capture after that session's actual close but **before close +1 hour**. Leave time for rate limits, all pages and provider delays. Then issue after close +1 hour, within twelve hours and before the next open:

```powershell
python scripts/ranking-feed.py capture --root research-results/ranking-live-001
# After the fixed decision cutoff:
python scripts/ranking-feed.py forecast --root research-results/ranking-live-001 --session YYYY-MM-DD
python scripts/ranking-feed.py status --root research-results/ranking-live-001
```

The forecast command selects the most recent replay-checked capture completed by the cutoff; it does not fetch after-cutoff inputs and mislabel them as decision-time data. Insufficient or stale history yields an explicit blocked decision. No eligible capture yields an error. Captures containing a later session are rejected by the existing journal.

For outcomes, refresh after the relevant maturity close, then settle. Use the same fixed installation and preserve known prefixes:

```powershell
python scripts/ranking-feed.py capture --root research-results/ranking-live-001
python scripts/ranking-feed.py settle --root research-results/ranking-live-001
python scripts/ranking-feed.py status --root research-results/ranking-live-001
python scripts/ranking-feed.py verify --capture research-results/ranking-live-001/captures/CAPTURE_ID
```

Mature outcomes append once; pending and unresolved cohorts stay visible. Status also lists monthly decisions missed since registration. No background task is installed: these are explicit commands that a local scheduler can invoke later using the captured calendar. The development environment has no persistent authenticated runtime on the user's computer. No future market outcome can be recorded now.

## Executed verification

- Seventeen feed tests plus seventeen ranking and four inherited journal tests passed on the original implementation (38 total); see v2 recovery validation below.
- TDD first failed for a missing module; subsequent failing tests exposed missing query/pagination replay checks, injected-transport actual-clock mixing and secret-bearing response retention before correction.
- The complete bootstrap/capture/forecast/maturity/restart test uses injected provider-shaped responses and simulated clocks. It proves orchestration and evidence boundaries, not provider access, real prices or predictive value. All nineteen issuer identities flow through the test.
- Real preflight exits 2 with `MissingCredentials` for all three expected variables. No authenticated HTTP request, actual-clock campaign, forecast or scheduler was executed. SIP and corporate-action entitlements remain unverified.
- Production C#, dependencies, existing workflows, certificate fingerprints and both blocking 80% C# coverage gates are unchanged. Existing main CI discovers the new Python tests. The local checkout is partial; full solution checks belong to exact-head CI.

## Primary provider references checked 2026-10-27

- [Alpaca historical bars](https://docs.alpaca.markets/us/reference/stockbars): raw adjustment, SIP/IEX distinction, pagination and symbol mapping.
- [Alpaca corporate actions](https://docs.alpaca.markets/us/reference/corporateactions-1): process-date filters, all-quality records, pagination and delayed availability limits.
- [Alpaca calendar](https://docs.alpaca.markets/us/reference/legacycalendar): market sessions including early closures.
- [Official Alpaca Go SDK models](https://pkg.go.dev/github.com/alpacahq/alpaca-trade-api-go/v3/marketdata): cash rate, ex date and split ratio fields.
- [Twelve Data adjustment documentation](https://twelvedata.com/docs): explicitly request `adjust=none`; the default daily split-adjusted convention is incompatible with this raw journal.

No candidate is promoted. Initial credential-absent checks above describe the original development run; the later authenticated validation below supersedes that access status. A genuinely before-outcome forecast and later financial validation remain separate.

## Version 2 recovery policy (2026-10-28)

New installations use `policy.v2.json` and `ranking-prospective-v2.py`. The original v1 policy, reader and historical rehearsal remain unchanged. The recovery release used `ranking-live-feed-v2`; the provider-boundary follow-up below uses feed v3. Do not upgrade an earlier installation in place or rewrite its registration/events: retain its original executable release for reading/replay and open a separately registered campaign. No automatic migration is performed.

A hash-bound `known-series.json` retains the last accepted observations per issuer even when that issuer is absent from the next capture. Each capture includes a bound copy of the prior known-series state. Replay regenerates and checks the state as well as the actual snapshot. The state supplies old timestamps only when freshly fetched and corroborated economic fields are identical. It never supplies cached prices to a missing issuer's current snapshot. A genuine economic change receives a new timestamp and still triggers the known-input revision check; reversed collection clocks fail closed. Backups must include these state files alongside raw captures and journals.

Settlement v2 emits immutable `RankingSettlementAttempt` events for recoverable incidents. Missing members or missing outcome sessions yield `PendingData`, rather than a terminal result. A complete fresh capture can later emit one `RankingOutcome=Complete`, preserving every original member and all prior attempts. Repeating the same attempt does not append a duplicate. Model inputs, issued forecasts and old events are never rewritten.

The default registered grace is ten calendar days after the maturity session close. After that deadline, remaining incidents produce one terminal `Unresolved` outcome. Data first observed after the deadline cannot turn an incomplete cohort into a successful one; data actually observed within the window may still be finalized later using its retained first-seen evidence. The deadline is an operational missingness rule, not a statistical acceptance gate. It is frozen in registration (validated range one to thirty days).

True input revisions and unsupported corporate actions yield `PendingReview`. Such review incidents remain sticky across attempts: a later response omitting the evidence is not approval. This version implements no manual override or automatic action certification. Without a separately defined review mechanism they finalize as unresolved at the deadline. Reports distinguish pending data, pending review, complete and terminal unresolved cohorts, retain attempt counts/incidents and never promote a model.

Validation after the recovery changes: 48 ranking/feed/v1/v2 tests and four inherited technical-journal tests pass locally (52 total). The initial A→B missing issuer→C identical regression reproduced false timestamp revision before correction. A complete installation test now recovers the original nineteen-member cohort, while a corroborated true price revision still produces `PendingReview`. Additional tests cover incomplete-maturity retry, duplicate attempts, grace expiry, late first observations, state tampering, backwards capture time and unchanged v1 reading. Full CI must be assessed on the corrected head, not the original green head.

## Authenticated validation and feed version 3 (2026-10-28)

The authenticated run at commit `44fe935a00774b221df257ec3516e4c82285452b` received all 19 primary histories, 8,664 Alpaca SIP bars and 852 corporate-action records. Initialization correctly blocked: a date-only Twelve Data upper bound excluded the last expected session for every issuer. An independent real ORCL request with `T23:59:59` recovered that session. See the provider's [historical boundary examples](https://support.twelvedata.com/en/articles/5214728-getting-historical-data).

New captures use `ranking-live-feed-v3`: explicit exchange-local `start_date=YYYY-MM-DDT00:00:00` and `end_date=YYYY-MM-DDT23:59:59`. Replay validates these exact bounds. The journal remains policy v2. Earlier captures/installations remain bound to their original script hash and must be read with their pinned executable commit; this change does not migrate or rewrite them. Use a new installation root after a blocked bootstrap.

An independent comparison of the original common 455 sessions found four field disagreements: QCOM low on 2026-08-20, EMR open on 2026-03-30 and 2026-09-02, and SO high on 2026-08-28. A mismatch excludes that issuer's entire current series, not only the discrepant row. Version 3 retains every disagreement's session, field, both provider prices, absolute difference and unchanged tolerance in its replay-checked receipt. It does not select a vendor as truth, average prices, interpolate, change the fixed universe or widen thresholds. Admission still requires 15 names and six sectors; a forecast keeps its original admitted membership through settlement.

Three new regression tests first failed with the original collector: date-only upper-bound exclusion, acceptance of a rebound date-only query during replay, and missing field-level discrepancy evidence. They now pass. The disagreement test also proves that three quarantined issuers leave sixteen admissible names and can initialize under the original support gate. This fixture result is not an authenticated acceptance claim; the fresh real-data rerun must be assessed separately.

Merger roles are interpreted explicitly for cash, stock, and stock-and-cash mergers: shareholder conversion belongs to `acquiree_symbol`, while `acquirer_symbol` identifies the buyer/survivor. A merger affecting an existing acquirer holder is retained as `informationalActions` in the replay-checked evidence, not applied as a conversion or cash entitlement to that holder. The acquired issuer remains unsupported and cannot be silently certified. Missing or ambiguous party identities block the capture. This follows the [official Alpaca schema](https://github.com/alpacahq/cli/blob/main/api/specs/market-data-api.json) and prevents an acquirer's separate same-day dividend from being mistaken for conflicting shareholder actions. Other unsupported action types remain conservative. Three additional regressions reproduce incorrect acquirer marking, false same-day conflicts, and incomplete/ambiguous role acceptance before correction.

Authenticated bootstrap at runtime commit `36061ecbfc2bd559413bc5213d41da9f641febe5` succeeded on 2026-10-28 with 456 complete sessions per provider and 16 eligible names across nine sectors. All four disagreements persist and QCOM/EMR/SO remain excluded. The installation uses actual receive/registration times, not a simulated or historical reconstruction clock. Six acquirer-context records in the captured price window are retained without inventing holder entitlements. All 72 local Python tests pass (54 ranking/feed/settlement, 14 frozen-panel research, four technical journal). No actual forecast, matured result, automatic scheduler, predictive promotion or order has been issued.

A second authenticated collection retained all sixteen accepted series and their original first-observation times identically. Both captures replay successfully. A complete installation copy, including known-series state, raw responses, modelset, registration and journal, was restored in another directory and reopened in a fresh Python process with identical files/status. Raw tampering in a disposable copy was rejected. An attempted forecast for the future 2026-10-30 decision was refused without a journal append; settlement without issued cohorts returned zero on repeat. These checks qualify this empty-journal operational state, not a future cohort's predictive performance or real matured settlement. The two completed real captures retained 44 responses; a separate rejected intermediate attempt is retained under its original executable version.
