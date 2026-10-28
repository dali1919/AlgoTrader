# Operational 63-session ranking journal

This increment makes a fixed ranking experiment recordable before outcomes. It does not validate a model, activate a scheduled feed, register a live campaign or create a trading strategy. The previous study remains `NoCandidatePassesFixedGate`.

## Fixed operational contract

- Nineteen declared US issuers and their sectors are retained from the feasibility screen. No replacement after observing outcomes. Admission uses only the supplied 253-session history available by the decision cutoff; at least fifteen names and six sectors are required. Every issuer receives an eligibility record, including missing inputs. This technical-only admission is a new operational policy, not the old native-complete accounting subset.
- Decide at the last registered exchange session close of each month **plus one hour**, allowing capture after the close. Capture inputs by that cutoff and record within twelve hours, strictly before the next session open. The actual-clock CLI rejects pre-registration, duplicate, future, late and nonmonthly decisions. Calendar entries must already include the 252-session lookback, next session and the 63-session exit. Supplied calendar evidence must be reviewed externally; ordering checks do not certify holidays or early closes.
- Freeze the exact 2026 `RidgeTechnical` artifact from the previous study, bound by SHA-256, and fixed cash Momentum252to21. No fitting, selection or annual refit in this registration. A future refit needs another explicit registration and mature-data review. Four technical inputs keep the prior return/volatility definitions. Scores are generated internally and are not probabilities.
- Buy at the next open, value at decision session +63 close, include later cash distributions reinvested at their ex-date close, exclude entry-day cash entitlement. Benchmark is the equal-weight gross return of the **original admitted members**. This is a label, not portfolio PnL.
- Inputs use raw unadjusted USD OHLC with explicit cash and share-split factors. Verified splits multiply held shares; the trailing cash index also uses the share factor. Unverified/unsupported actions, simultaneous split/cash, absent outcome bars, missing members or revised known prefixes make the entire cohort `Unresolved`. All original members and incident reasons remain visible; no changed benchmark is computed. `Unresolved` settlement is terminal in v1: retain a separate investigation, never rewrite it into a successful cohort. Silent vendor omissions remain outside assurance.
- Report every pending, blocked, complete and unresolved cohort. Complete-cohort IC (average ties), Ridge MSE and zero-reference MSE are descriptive, with explicit undefined IC. No aggregate selection, inferential success, profitability, automatic promotion or trading gate is emitted. Incomplete cohorts cannot support a success claim. A future confirmatory campaign requires a separately registered precision/support/stopping rule; installing this tool does not provide one.

## Implementation and evidence boundaries

`scripts/ranking-prospective.py` reuses the existing `technical-prospective.py` lock, UTC validation, hashing, fsynced append and chain reader. It generates ranking forecasts rather than accepting externally supplied scores. Registration binds model, policy, calendar, declared source revision and the actual two script hashes. Capture and receipt bytes are retained in `captures/` by content hash and checked on reopening. A source commit string is a declaration; script hashes verify local implementation bytes, not that the declared Git revision contains them.

The receipt is an **external review contract**, not a new independent data qualifier. A caller must actually reconcile price basis, corporate actions, raw source provenance and calendar before setting `ReviewedNormalizedCapture`. This CLI has no provider downloader, credential handling or assertion that a Boolean attestation proves vendor truth. It does not accept the old split-adjusted OHLC receipt as raw cash-return qualification. Live capture/normalization and exchange-calendar qualification remain prerequisites for actual registration.

Actual-clock commands expose no time override. Test/rehearsal library calls use injected clocks and persist `ClockMode=SimulatedClockRehearsal`; the rehearsal is not prospective evidence. Marked reconstructed snapshots are rejected by actual-clock forecast registration. A local chain detects accidental editing, not an adversarial writer replacing the entire directory; there is no independent timestamp authority. A crashed writer can leave a lock; inspect the chain and ensure no writer is active before manually removing it. Truncated events fail closed. Calendar updates, source revisions and implementation changes require explicit migration/new registration, not edits to the existing run.

## Input shape

An exchange calendar is JSON with `evidence` and ordered `sessions`, each containing ISO `session`, explicit UTC `openAt` and `closeAt`. The same calendar bytes are hash-bound through registration and receipts. Calendar dates may include known future sessions; future market bars cannot enter a decision snapshot.

A normalized snapshot has:

```json
{
  "currency": "USD",
  "priceConvention": "RawUnadjusted",
  "capturedAt": "2026-10-30T20:30:00Z",
  "series": {
    "ORCL": [{"session": "2026-10-30", "availableAt": "2026-10-30T20:10:00Z",
      "open": 100, "high": 102, "low": 99, "close": 101,
      "cash": 0, "split": 1, "action": "None"}]
  }
}
```

The abbreviated example is not sufficient history. Every available issuer needs ordered bars; unsupported action kinds remain explicit. A supported split uses `action=Split`, its positive new-shares/old-shares `split` ratio, and `actionVerified=true`. Do not assign this flag based on ratio alone. Cash is per share on that day's raw basis; simultaneous cash/split is deliberately unresolved.

A separate receipt contains `snapshotSha256`, `calendarSha256`, `status=ReviewedNormalizedCapture`, and nonempty `evidence` describing the actual source/basis/action/calendar review. Raw vendor captures must be retained by the caller; snapshot and receipt bytes are automatically archived by this journal. Raw bytes are not fetched or independently verified by the journal.

## Commands

Run from repository root with Python 3.12; the journal uses only the standard library. Use new directories. Supply a real reviewed calendar and normalized snapshots; the following commands do not manufacture them.

```bash
python3 scripts/ranking-prospective.py register \
  --policy research/prospective-ranking/policy.v1.json \
  --models research/new-panel-ranking/results/2026-models.json \
  --calendar REVIEWED_CALENDAR.json --source-commit EXACT_SOURCE_SHA \
  --output ranking-run
python3 scripts/ranking-prospective.py record-forecast \
  --registration ranking-run --session YYYY-MM-DD \
  --snapshot DECISION_CAPTURE.json --receipt DECISION_RECEIPT.json
python3 scripts/ranking-prospective.py record-outcomes \
  --registration ranking-run \
  --snapshot MATURE_CAPTURE.json --receipt MATURE_RECEIPT.json
python3 scripts/ranking-prospective.py report --registration ranking-run
```

Repeat outcome recording safely: mature cohorts settle once, pending cohorts stay pending. Reopening validates prior captures before a new append. Missing data at maturity creates a visible unresolved cohort rather than disappearing from the denominator.

## Executed operational rehearsal

`results/rehearsal-summary.json` records a single fixed historical walkthrough, decision 2026-02-27 through maturity 2026-05-29, nineteen members. The original nineteen chart bytes match the inherited retained manifest. The rehearsal requires no retained split or capital-gain event from the feature window onward; this avoids assigning raw-price semantics to split-adjusted chart history. Other omitted actions and vendor truth are not independently certified.

Decision registration/capture times and close availability are **simulated**. The actual vendor captures occurred later. The inherited vendor calendar uses the declared 16:00 New York convention, without independent early-close qualification. None of these clocks are historical ingestion evidence. Split and unsupported-action behavior is tested separately with synthetic fixtures.

The rehearsal records forecasts, reopens the journal, settles all nineteen members, and verifies idempotency. An independent multiplicative calculation matches gross cash labels within 2.23e-16. This operational drill is not a new predictive test; its one-date ranking scores must not justify model selection. Compact output is committed; retained inputs and complete normalized captures/journal are kept in the reproduction dossier.

```bash
python3 scripts/rehearse-retained-ranking.py \
  --inputs RETAINED_INPUTS --output NEW_REHEARSAL_DIRECTORY \
  --source-commit EXACT_SOURCE_SHA
python3 -m unittest discover -s scripts/tests -p '*prospective*.py' -v
```

## Validation and activation status

Seventeen new boundary/operational tests and four inherited journal tests pass locally. Initial TDD failed because the ranking module was absent; subsequent checks exposed calendar-byte rebinding before correction. Existing main CI discovers the new tests without modifying workflows, certificate fingerprints or the two blocking 80% production C# coverage gates. No production C# or dependencies change. This checkout is partial: no full local solution build/test is claimed.

The original rehearsal executed no live registration, provider collection, scheduler, broker connection or predictive activation. The subsequent authenticated feed-v3 validation on 2026-10-28 registered a separate actual-clock research installation with 16 eligible issuers across nine sectors; no forecast, scheduler, broker order or predictive activation followed. Scheduling and a confirmatory statistical protocol remain separate follow-ups; a few overlapping cohorts do not establish an edge.

## Provider integration

The [provider capture adapter](LIVE_FEED.md) supplies source-linked normalization, raw response replay and installation commands for the journal. Authenticated capture and actual-clock initialization succeeded after correcting Twelve Data date bounds and merger holder roles. QCOM, EMR and SO remain explicitly quarantined for provider disagreements; the original support gate is unchanged. This supersedes the earlier missing-credentials status and manual-input-only boundary for the integrated path; standalone journal receipts retain their original external-review contract.

## Versioned recovery follow-up

New integrated installations now use [policy.v2.json](policy.v2.json) and `scripts/ranking-prospective-v2.py`: last accepted issuer observations survive transient capture loss; append-only settlement attempts can remain PendingData/PendingReview through a registered grace period. The v1 procedures and results above are retained unchanged as historical scope. See [the live-feed recovery policy](LIVE_FEED.md#version-2-recovery-policy-2026-10-28) before creating a new campaign. Existing v1 registrations/events are never rewritten or automatically migrated.
