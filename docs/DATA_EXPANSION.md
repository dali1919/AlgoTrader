# Qualified data expansion

The business objective is to increase usable issuer coverage and continuous history for later model development and testing. Raw file count, daily copies of unchanged fundamentals and the number of current tickers do not measure that objective. This phase acquires and qualifies data; it does not authorize fitting models, revisiting return outcomes or claiming a trading advantage.

## Scope and acceptance

Retain every selected issuer, including failed captures and periods with no complete factor vector. Report the following separately:

| Layer | Evidence | Permitted interpretation |
| --- | --- | --- |
| Raw acquisition | Source URL, observation time, issuer identity, retained bytes and SHA-256 | Source availability |
| Fundamental qualification | Native parser, filing-bound debt evidence, publication timing and 180-day freshness | Per-feature support and complete nine-factor intervals |
| Market qualification | Retained independent reference, calendar/OHLCV controls, explicit adjustment and return conventions | Admitted prices within the reviewed scope only |
| Security and events | Historical identifiers, listing lifecycle, splits/distributions and event treatment | Historical security continuity within the reviewed scope |
| Joint eligibility | Intersection of the preceding gates, feature lookbacks, target maturity and chronological fold rules | Eligible observations for a separately registered study |

The existing Lot 2 certificate is not transferred to new instruments or dates. A complete Yahoo calendar is not independent price corroboration. A current SEC ticker-to-CIK mapping does not establish historical investability or eliminate survivorship bias. Raw adjusted closes do not establish economic total returns.

## Frozen feasibility pilot

The [25-issuer protocol](../research/data-expansion/pilot-25.protocol.json) records a contemporary feasibility roster, five declared selection strata, source-code reference and ticker-capture hash before the campaign's acquisitions and before any corresponding return review. It is neither an historical index constituent list nor an untouched issuer holdout. Some names may already have appeared in earlier development work.

Retain current CompanyFacts and submissions for each selected CIK. Bind exact index, calculation and consolidated instance captures to CompanyFacts using the existing collector. Keep unavailable sources and unqualified accounting partitions visible. A current-vintage SEC capture supports explicitly declared `HistoricalReconstruction`; it does not reconstruct the historical contents of CompanyFacts as observed at the time.

No issuer-specific debt exception, residual debt, absent-as-zero rule or lease substitution is introduced to improve coverage. The canonical borrowing concepts include bank loans/notes payable, other short-term borrowing, current/noncurrent related-party notes, and explicitly noncurrent standard notes/convertible borrowing; all statement, context, disjointness and reconciliation controls still apply. Lease-inclusive `DebtCurrent` requires a proven disjoint decomposition. Version 2 markers invalidate legacy admissions across current builders, preprocessing and study inputs. Network interruptions receive bounded retries and then an explicit blocked disposition.

## Reproducible inventory

Use the retained, ordered session calendar and the actual native runner, without fitting a model:

```bash
python3 scripts/collect-debt-calculations.py inputs.json captures

dotnet run --project research/fundamental-qualification/Runner/FundamentalCoverage.Runner.csproj -c Release -- \
  captures/inputs-with-calculations.json sessions.json intervals.jsonl

python3 scripts/expansion_inventory.py intervals.jsonl sessions.json inventory.json
```

Inputs use the [debt evidence contract](DEBT_QUALIFICATION.md). Keep the status ledger beside the interval file: the inventory only measures issuers present in the supplied intervals, so reconcile it against the frozen roster and every runner disposition. Verify raw hashes with the native source reader; the inventory itself does not revalidate filing XML.

The inventory rejects missing/overlapping session partitions, nonfinite values, implicit Boolean completeness, unknown debt policies, missing complete-row evidence and calendar rebinding. It reports:

- Total available sessions for each of the nine features, preserving partial feature coverage.
- Complete issuer-sessions and the longest continuous complete run for each issuer.
- Minimum, median and latest cross-sectional breadth over the explicit calendar.
- Distinct complete numerical vectors, which are not necessarily independent samples or distinct filings.
- Sessions where debt alone prevents a complete vector, as an upper bound for further accounting investigation.

Always compare identical calendars when measuring an incremental gain. Distinguish a candidate's long raw history from its qualified history; sum neither before/after runs nor overlapping fundamental states as new observations. Keep the immutable baseline, new outputs, source-code identity, output hashes and exclusions.

## Expansion decisions

Prioritize work by qualified issuer-sessions and continuous history recovered per unit of effort, accounting for sector and time concentration. Investigate recurring standard-concept failures before custom issuer tags. A semantically correct rule with no observed coverage gain must be reported as such. Missing operating-income support is a different blocker from debt; do not substitute pretax income merely to obtain a complete vector.

Expand by measured batches only after reviewing capture yield, accepted accounting periods, per-feature coverage, joint eligibility and acquisition cost. A 150–300 candidate universe or 80–150 issuers per date is a planning hypothesis, not a demonstrated statistical requirement or an acceptance certificate. Historical delistings, mergers and constituent history need dedicated source evidence before making survivorship-controlled claims.

Before subsequent research, freeze chronological folds and feature definitions, reserve an uninspected final time segment, require mature 63/252-session labels if those horizons are retained, and purge overlapping label intervals at each boundary. Fit preprocessing inside each training fold. Repeated daily fundamentals and correlated issuers do not create independent observations. See [research validation](RESEARCH_VALIDATION.md) for the study controls.

If an independent market reference or its credentials are unavailable, complete the fundamental and availability audits and record market/joint admission as blocked. Do not waive the gate, silently change provider conventions or describe raw acquisitions as training-ready.

## Larger feasibility pilot

The [100-issuer pilot](../research/data-expansion/PILOT100.md) adds a frozen roster, resumable source capture, explicit lifecycle stress cases and native per-feature coverage reporting. Its bounded filing sample measures feasibility and does not replace the earlier exhaustive issuer evidence or establish new market/joint admission. No model training is part of that campaign.


## Authenticated primary market capture

The [authenticated market pilot](AUTHENTICATED_MARKET_PILOT.md) provides quota-bounded primary collection and independent all-field OHLC diagnostics for the frozen roster. Numerical corroboration, historical security identity and native joint admission remain separate. Credentials stay outside tracked configuration and evidence bundles.
