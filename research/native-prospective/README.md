# Native Short LightGbm prospective replication

This campaign follows PR #62's exploratory five-session signal on **new future
observations**. It reuses the native APIs, feature builder, classifier,
independent calibration, content identities and immutable SQL prediction store.
It introduces a separate SQLite operational ledger and a small operator CLI;
there is no production endpoint, model promotion, dependency upgrade or trading.

## Registered design

The full protocol is `protocol.json`, registered in commit
`4070ed4a3c4ee7b6546f781808babcc23b955e35` before fitting this campaign's
candidate or issuing a prospective forecast. Use the exact file from that commit;
registration requires its SHA-256. Changing the study after its first decision
requires a separately named/versioned campaign and preregistration.

- First decision: **2026-10-30** close. Fixed panel: the same 16 assets as the
  development study; one default native LightGbm Short candidate is fitted once.
- Fit labels strictly before 2024-10-29; independent calibration labels strictly
  before 2026-10-29. Freeze model, fit inputs and both references before first close.
  The training history remains `HistoricalReconstruction`; future native issue
  requires `StrictObservedAsOf`. These are distinct claims.
- 126 scheduled decision dates. At 63 mature complete dates, descriptive reporting
  only. At 126, one final replication comparison against both references, with
  seed 1919, 5000 paired circular bootstrap draws, 20 date blocks and two-comparison
  Bonferroni adjustment. No optional stopping, refit, variant or asset selection.
- Final gate: positive adjusted lower logloss gain bound against both references,
  nonnegative Brier gain against both, positive gain against both in each of the
  three 42 date blocks, and complete126/126coverage.
- Five-session target follows production exactly: next-session **open** to fifth
  session close, 20 bps multiplicative cost, default five ordered classes. This
  evaluates probability forecasts; it does not measure executable portfolio PnL.
- A replication gate pass remains `PredictiveValidation=NotEstablished` until a
  separate review. The fixed surviving panel and revised training history remain
  limitations. No order/promotion API is called.

## Issuance, outcomes and failures

For each date, all 16 forecasts must reach the local atomic ledger **after close and
strictly before the next scheduled open**. Their API issue timestamps, request
hashes, model identity, source capture cutoffs, 50 features and probabilities are
validated and independently replayed by the native predictor. The ledger records
both an atomic panel and a post-commit receipt. A missing/interrupted/late receipt
invalidates that date, including a commit crossing the entry deadline.

Partial native API writes can be retrieved on retry with the same deterministic
request IDs, but only a timely complete local panel counts. Missing dates stay
`Missed`; the tool never manufactures an earlier timestamp or backfills a forecast.
Native requests bind the first request parameters, including its decision instant;
replay uses GET before POST rather than changing the request under an existing ID.

Outcomes use the first accepted subsequent strict native input, with all five
exact future sessions. A changed issued split-adjusted price prefix is refused;
there is no silent mixing of adjustment bases or retroactive relabeling. Future
splits, trading suspensions or calendar changes can therefore invalidate coverage.
That is a disclosed restriction of this first replication, not missing evidence
that can be filled with a new retrospective run.

SQLite FULL synchronization, transactions, uniqueness constraints, UPDATE/DELETE
refusal triggers, chained event hashes, native SQL records and private snapshots
provide operational evidence. They are **not an independent timestamp authority**;
an administrator able to replace the whole installation is outside this trust
model. Back up private state regularly. Nothing detailed is pushed to GitHub.

## Build and operate

Use .NET 8 and the frozen Alpaca SIP split-adjusted installation. Never use provider
fallbacks or mix the alternative TwelveData close basis into this campaign.

```powershell
dotnet build src/AlgoTrader.Host/AlgoTrader.Host.csproj -c Release --warnaserror
dotnet build research/native-prospective/Runner/NativeProspective.Runner.csproj -c Release --warnaserror
dotnet test research/native-prospective/Tests/NativeProspective.Tests.csproj -c Release
python -m pip install -r scripts/forward-audit-requirements.txt
```

The private campaign dossier contains the registered `prospective.db`, native
installation database backups, a portable `appsettings.json`, the calendar,
initial monitoring and exact IDs. **Continue that ledger; do not register a second
candidate.** Extract its `installation` directory on the Windows machine, keep the
same 16-asset Alpaca configuration, and place native admin/Alpaca credentials in
the task user's environment. Credentials are not supplied in the dossier or task
arguments. Disable the research worker and automatic DataHub worker; the campaign
CLI invokes only bounded native market bootstrap and prediction operations.

Test the operator entry point, then install its daily interactive Windows task:

```powershell
./research/native-prospective/Invoke-NativeProspective.ps1 -CampaignDirectory C:/AlgoTraderCampaign -StartHost
./research/native-prospective/Register-NativeProspectiveTask.ps1 -CampaignDirectory C:/AlgoTraderCampaign
```

The operator script starts an isolated host, waits for readiness, invokes native
bootstrap (yesterday UTC is the native collector's target), processes issuance
and matured labels, exports a fresh snapshot, analyzes its fixed checkpoints,
and stops only its own host. Run daily at 09:00 on a Europe/Paris machine, including
weekends; this admits the previous close before the next US open. The initial
October 30 decision can first be collected October 31 morning. The machine must be
on and the task user signed in; interactive scheduling avoids storing a Windows
password. This session **cannot install or verify a task on your Windows machine**.
`Register-ScheduledTask` changes local task state only when that script is run.

Failed collection/issuance returns a failure; the script still exports the
schedule. Monitor task history and `monitoring/*-report.json`. Do not treat a
scheduler definition as proof that a future run happened. `Missed`,
`InvalidReceipt`, `AwaitingOutcome` and immature dates remain visible. If a date
is invalid/missed, the final gate cannot pass. Retain failures and make any new
study a new preregistration, never restart this study to hide a missed date.

With the retained calendar, decision 63 is 2027-02-01 (label close February 8),
decision 126 is May 3 (label close May 10). Their normal morning collection/report dates
are **2027-02-09** and **2027-05-11**. These depend on the frozen calendar.

### CLI reference

The CLI only accepts an authenticated loopback HTTP native host and refuses
redirects. It reads `ALGOTRADER_ADMIN_TOKEN` from the process environment.

```text
register protocol.json calendar.json http://127.0.0.1:5107 new-ledger.db protocol-commit protocol-file-sha256
tick http://127.0.0.1:5107 ledger.db new-snapshot.json
export ledger.db new-snapshot.json
```

`register` calls native training once and retains the exact candidate; `tick`
collects market history, retrieves/issues native predictions, atomically records
timely complete panels, then settles older dates. The final five label sessions
use explicitly tagged outcome-only native requests and do not become new study
decisions. All snapshots/reports require a new path. The Python report relies on
the native export's hash/availability validation and independently checks pairing,
prices/labels and metrics; it is not a second implementation of all 50 features.

```powershell
python scripts/analyze-native-prospective.py new-snapshot.json new-report.json
```

## Verification

NUnit uses synthetic native series, actual LightGbm training, actual production
inference and isolated SQLite files to exercise registration, the complete
issue/restart/maturation path, wrong model/probabilities/temporal mode, late source
captures, incomplete panels, entry-open boundary, missing future sessions,
changed adjustment prefixes and immutable persistence. Python tests cover fixed
checkpoints, missing/duplicated support, target replay, probabilities, final
success/failure and exact registered bootstrap parameters. The dedicated workflow
runs these controls and formatting without modifying Lot2's certified CI file or
changing either production coverage gate.
