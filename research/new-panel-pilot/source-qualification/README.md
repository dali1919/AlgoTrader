# Retained-source qualification and frozen historical subset

Registration commit: `bb2071974ff9b12a4c2dc8345df8aaa6dab4c4e9`, before executing this source/formula qualification. Parent: merged PR #55 at `ed2c8fa29e67e3170516e2047eec0d846103f95b`. Captures and economic periods had already been inspected. This is qualification of retained reconstruction evidence, not a fresh predictive test or an independent vendor/filing audit.

## Decision and precise scope

The fixed source/formula and all-action policy passes its conditional support gate. Freeze **1,669 issuer/month rows across 97 monthly dates** as `QualifiedRetainedHistoricalSubset`, with exact memberships, four native features, next-open cash-return labels, maturity dates and equal-weight-panel relative labels. This frozen historical research subset may support a separately registered experiment; it does not authorize training or deployment by itself.

All 19 original issuers and all 4,674 issuer/date observations remain in the audit. No issuer was substituted. The original pilot's 106 supported dates and the native-complete follow-up's 104 remain their distinct historical results. The stricter qualification yields 97. No 2006–2008 date qualifies; the surviving dates are discontinuous, first August 2010 and last June 2026. Present-day surviving names do not establish historical investability.

## Independent accounting replay

`scripts/qualify-new-panel-sources.py` imports neither the pilot/parity scripts nor production code. It validates inherited evidence/source hashes, the exact capture manifest, official current ticker/CIK identities, frozen sector assignments, native observation keys and decision instants. Bind inherited monthly membership bytes to the original committed screen, so altered quarantine flags cannot pass silently.

Independently resolve raw USD SEC aliases by period/accession precedence, then select versions published strictly before each decision. Publication is filing day plus one New York local midnight. Reconstruct signed continuing/discontinued operating cash-flow totals only within the same accession and only if an explicit total is absent. Rebuild discrete flows from compatible cumulative source periods, retaining both raw dependency references and their latest publication time. Retain source values and JSON row paths; do not discard a formula mismatch as a data exclusion.

All **82,452 native dependency references** replay their exact values, versions, publication times, issuer/unit and capture observation times, including **14,655 derived references**. Direct source hashes match the raw capture; derived native hashes are checked for shape and preserved, but their .NET serialization hashes are not independently regenerated. Their underlying values/publication dependencies are replayed from the raw captures.

Recompute RevenueYoY, NetMargin, CfoToAssets and Accruals using coherent annual or continuous four-quarter flows and mean current/year-ago assets. **13,005 nonmissing feature values** across all complete and partial snapshots match with zero maximum numerical error; missingness must also match. The native 125-day candidate boundary is retained, including the previously identified ambiguous SHW quarters. Nothing is changed in production to fill them.

This establishes consistency with retained SEC companyfacts. It does not reconcile those API facts against original XBRL/10-K documents, verify historical ingestion, certify the API's accounting truth or independently validate every native derived-content hash.

## Market and action qualification

Validate all **105,374 market session rows**, nineteen matching retained calendars, aligned finite coherent OHLC/adjusted arrays, currency and cash events. Reconcile vendor adjusted-close factor changes with retained cash distributions at the inherited fixed tolerance; no unexplained factor anomaly is found. Identical vendor calendars are not an independent exchange-calendar certification.

Conservatively quarantine **all sixteen retained noncash event sessions**, including conventional splits. No vendor split heuristic certifies an event. At a decision, an event or factor anomaly in `[i-252, i]` makes that issuer ineligible using information observable at that decision. An event in `(i, i+63]` on an otherwise admitted member invalidates the whole monthly date. Never improve the relative benchmark by dropping only that future-affected member. Preserve all nine inherited whole-date quarantines even if the newer completeness/action rule removes that member. There are **eighteen quarantined monthly dates** overall, including dates below the support threshold.

Seven formerly supported dates no longer qualify: March/May/June/July 2013 and December 2020–February 2021. These coverage decisions apply a registered data rule, not a model-outcome optimization. Whole-date future-action quarantine is retrospective and cannot be described as an executable ex-ante selection rule. Vendor-omitted actions remain outside assurance.

## Frozen labels and independent cross-check

Buy at next-session open and value at the close of decision session +63. Exclude an entry ex-date dividend; reinvest later cash dividends at the retained ex-date close on the retained split-adjusted basis. Subtract the exact admitted panel's equal-weight gross cash return. Record each exit session as label maturity. These overlapping gross forward returns are not strategy PnL or a wealth curve.

A separate checker, retained in the evidence archive, rebuilds all 246 memberships and eighteen whole-date quarantines directly from native features and retained events. It replays all **1,669 cash labels** with multiplicative wealth rather than the qualifier's log-wealth method, checks maturity and exact relative-label centering, and validates frozen output hashes. Maximum cash-label error is **2.64e-15**.

Twenty-one local boundary/integrity tests pass. TDD records an initial missing-auditor failure, an inherited-membership-tampering failure, a CSV newline-binding failure and a native source-binding failure before correction. The committed reference and retained CSV may differ only by CRLF/LF conversion; any membership or quarantine value change still fails. New audit tables use canonical LF line endings. A canonical native-producer binding and source-bound regression test link the freeze to actual repository source bytes; all eight native Git blob identities are verified. Canonical native replay preserves the original snapshots and every numerical qualification table byte for byte. The full qualification is rerun against this binding, rather than accepting the earlier terminal-newline differences in copied sources. The complete retained-data execution passes. No production C# source, workflow, certificate fingerprint, dependency or coverage gate is changed. Full solution checks are delegated to the unchanged CI; the local checkout is partial.

## Reproduce

Use the retained raw captures and complete native-output directory from the evidence archive, Python 3.12 and the merged repository source:

```bash
python3 -m unittest discover -s scripts/tests -p test_new_panel_sources.py -v
python3 scripts/qualify-new-panel-sources.py \
  research/new-panel-pilot/source-qualification/protocol.v1.json \
  RETAINED_INPUTS RETAINED_NATIVE_OUTPUT NEW_OUTPUT_DIRECTORY
```

The output directory must not exist. `freeze-receipt.json` binds the qualification protocol, original input/native evidence, script, all 4,674 observation rows, 82,452 dependency traces, monthly membership, frozen 1,669-row history and summary. The compact receipt, monthly ledger, history and independent proof are committed under `results/`; full source traces remain in the evidence dossier. A modified capture, native file or inherited membership fails before outputs are created.

## Follow-on experiment

The [registered three-model comparison](../../new-panel-ranking/README.md) has now executed on this exact frozen subset. Neither primary claim passes its fixed gate, so no model is promoted. The registration requirements below describe the frozen procedure used by that follow-up; they do not authorize another tuning pass.


Register one bounded Momentum / technical Ridge / combined Ridge comparison on this exact frozen subset. Before fitting, fix chronological partitions and maturity purge, date weights, all parameters, selected baseline, uncertainty and precision rule, and stopping policy. Previous 2024–2026 periods and this present-day issuer screen are development evidence, not untouched confirmation. No new fitting, parameter selection, promotion or serving activation is performed by this qualification.
