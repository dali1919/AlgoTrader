# Lot 2 engineering remediation

> Historical campaign record. Read [current Lot 1/Lot 2 status](README.md) first. The later retained Yahoo reference rule adjudicated all 933 raw-close differences for the declared reconstruction scope, and Windows issued the scoped reference-deployment certificate. Earlier counts, unresolved price statements and local/Windows execution limitations below are not the latest scoped verdict. The separate global qualification remains ungranted.

This increment enforces dated instrument/universe identity and adjustment-factor vintages in the stored-market research path, adds an independent split/dividend/FX oracle, extends NYSE references to 2025/2026, and verifies persistence restart/native source reads after controlled-corruption recovery. It also retains provider reconciliation, equal-capture safeguards and the corrected DBR-004 disposition. It does not issue a complete financial certificate.

## Price selection

Set `DataHub:Assets:<asset>:PriceReconciliation` with `AbsoluteTolerance`, `RelativeTolerance` and optionally `CompareAdjustedClose`. The tolerance is additive: `absolute + relative * abs(preferred-provider price)`. Relative tolerance is a fraction (0.01 means 1%). Declare values appropriate to the instrument, currency and convention; the software does not invent universal financial thresholds.

Example asset fragment:

```json
{
  "PriceReconciliation": {
    "AbsoluteTolerance": 0.01,
    "RelativeTolerance": 0.001,
    "CompareAdjustedClose": true
  }
}
```

Reconciliation requires an explicit stable instrument consistent with the asset currency. Only the latest eligible observation per provider is compared, after availability/knowledge cutoffs. Instrument, catalog version, bar size and adjustment profile must match; adjusted comparisons additionally require matching conventions. Unknown providers, non-finite/non-positive prices, missing identity and discrepancies outside tolerance stop the research selection with an explicit error; the stored-research HTTP endpoint returns 422 for unreliable evidence. Retained source observations are not deleted. Exact same-instant evidence uses a stable version ID; contradictory same-instant evidence is rejected rather than selected by input order.

Policy values are retained per asset in the market-input manifest and included in its input hash, so changing tolerances cannot silently reuse the same research fingerprint.

Legacy assets without this optional policy preserve provider-priority selection. Such assets are not thereby financially reconciled or certified. An independent numeric price oracle is still required for DBR-018, as are independent adjustment-factor vintages and corporate-action truth for DBR-015/016/017. Raw research prices are not silently replaced by adjusted quotes.

## Independent calendar reference

`Catalog/nyse-2026-reference.json` records publisher URLs, publication/capture dates, the 2026 holiday/early-close facts and NIST DST boundaries. `nyse-2026-snapshot.json` expands these into 365 explicit dates using independent fixed UTC offsets; NUnit checks storage/restart, 251 scheduled sessions, both DST transitions and the two early closes.

Sources:

- [ICE/NYSE announcement, 2025-12-23](https://ir.theice.com/press/news-details/2025/NYSE-Group-Announces-2026-2027-and-2028-Holiday-and-Early-Closings-Calendar/default.aspx)
- [NYSE core session hours](https://www.nyse.com/trade/hours-calendars)
- [NIST 2026 DST boundaries](https://www.nist.gov/pml/time-and-frequency-division/popular-links/daylight-saving-time-dst)

The 2026 fixture covers the announced NYSE core-equities schedule. The additional 2025 fixture described below incorporates a separately published exceptional closure. Neither is an exhaustive intraday-halt history, coverage of other venues/years or proof that the local system observed publications before their retained capture date. DBR-023/026 therefore remain only partially qualified.

## Offline backup and restore

The Python standard-library operations script is deployment tooling; it does not introduce Python into the application data path or change the injected .NET persistence providers. Stop application and external-content writers first. Supply every required database and every external content directory; add separate research, historical, trading or dataset stores explicitly when deployed.

Configuration example (paths must match the deployment):

```json
{
  "Databases": {
    "Equity": "/data/equity.db",
    "Macro": "/data/macro.db",
    "News": "/data/news.db",
    "Risk": "/data/risk.db",
    "Research": "/data/research.db"
  },
  "ContentRoots": { "documents": "/data/document-content" }
}
```

```sh
python3 scripts/manage-sqlite-recovery.py backup --configuration recovery.json --destination backup-001 --writers-stopped
python3 scripts/manage-sqlite-recovery.py restore --backup backup-001 --destination restored-001 --rpo-seconds 900 --rto-seconds 60
python3 scripts/manage-sqlite-recovery.py incident --configuration recovery.json --destination incident-001 --incident-id INC-001 --notes "Observed symptoms, workload, logs and disk-health evidence; unknown items stated explicitly" --writers-stopped
```

The numeric budgets above are command examples, not approved production SLOs. Restore requires explicit budgets and measures backup age and verification/copy duration. Application startup/rebuild time is outside that measured duration and must be included in a deployment recovery qualification.

Backup reserves write access on all declared SQLite stores before copying. An active writer prevents publication. Each committed snapshot passes full integrity/FK checks and deterministic schema/table-content comparison, including immutable rows and migration ledgers. External content files, raw captures stored in SQLite and all declared stores are retained. A sealed manifest binds byte sizes/hashes and logical row counts/content hashes. Restore verifies the original and copied package, checks RPO/RTO, and publishes only into a new destination after verification. Partial or invalid packages are not published; existing destinations are never intentionally overwritten. Hashes establish package consistency, not publisher authenticity or financial correctness.

The recovery drill uses actual specialist schemas and synthetic market/macro revisions, raw captures and external content. A representative deployed corpus, complete declared file inventory, approved budgets and application restart validation are still required to close DBR-070 operationally.

Incident capture preserves original database/WAL/SHM/journal bytes and analyzes separate expendable copies. It records symptoms and leaves root cause explicitly unresolved. It performs no repair of the original files. A real incident's workload, host logs and disk-health evidence are still required for DBR-074.

## Evidence policy

Lot 1 remains a historical assessment. Where production code changes, its original bytes are archived and checked against the original SHA256, while Lot 2 binds the current bytes and fresh execution. No old passing execution is relabeled as a test of changed code. Current dispositions and precise remaining blockers are in LOT2_INTEGRITY.json.

## Dated identity and adjustment vintages

`InstrumentDefinition.TradableFrom` and `TradableUntil` declare a tradable lifetime
with an exclusive end. A declared end requires a start and must be later than it.
Null bounds preserve existing serialized catalogs. History requests split at these
boundaries and omit nontradable periods, even when provider mappings remain open.
Stored-data discovery now resolves each eligible provider revision against the
supplied dated catalog: membership, lifetime, provider symbol, stable instrument
identity and catalog version must agree. An old constituent can be resolved in its
historical window even when current provider configuration uses another ticker.
Daily bar dates use the existing UTC session-date convention.

The retained S&P DJI factual reference covers only the TWTR-to-ACGL index transition
effective before opening on November 1, 2022. This is not a delisting date or a
complete S&P 500 membership inventory. Lifecycle tests remain synthetic.

`MarketBarInput.AdjustmentVintage` and native market observations optionally retain
`VersionId`, `PublishedAtUtc`, `CapturedAtUtc` and lowercase `ContentSha256` for the
factor source. Invalid or orphan metadata rejects the whole write batch. A changed
factor version produces a distinct immutable revision even when the quote is equal.
Legacy null metadata is omitted from serialization to preserve existing hashes.
Adjusted provider reconciliation now requires this metadata, publication no later
than simulation cutoff, capture no later than knowledge cutoff, and factor capture
no later than observation capture. Raw-price reconciliation does not use the factor.
This deliberately makes previously unqualified adjusted comparisons fail closed.
Source identifiers and hashes alone do not prove that a provider's historical factor
file is authentic or complete; those references still need to be retained/reviewed.

## Independent financial arithmetic

Run `python3 scripts/verify-market-return-reference.py <reference.json>` to compare
separately sourced raw closes/actions with an adjusted-price series. Exit codes are
0 for agreement, 2 for a discrepancy, and 1 for invalid/missing evidence. The JSON
contract is demonstrated in `scripts/tests/test_market_return_reference.py`.

The explicit convention is `ReinvestGrossAtEventClose-v1`: each action's
`CashPerOldShare` is per share immediately before that action; cash is converted by
`CashFxToPriceCurrency` and reinvested at that session's closing price. Split and
cash events on one session must be combined explicitly in these units. The gross
interval factor is `(SplitRatio * Close + CashPerOldShare * FX) / PreviousClose`.
Every interval is compared, preventing offsetting errors from hiding in an endpoint
return. Reverse splits, compounded reinvestment and independently versioned FX are
supported. Taxes, fees, net indexes and other provider conventions are not implied.

Prices declare a stable document-level instrument and currency, unique ordered
sessions, raw `Close`, `AdjustedClose`, separate `Source` and `AdjustedSource`.
Actions declare `ExSession`, ratio, cash amount/currency/FX and `Source`; foreign
currency requires `FxSource`. Each source requires version, SHA-256, publication
and capture instants with explicit offsets normalized to UTC before session/cutoff comparison. Inputs are bounded, prices must be
positive/finite, and reference vintages must be eligible at cutoff/known-by.
Absolute/relative tolerances are caller-declared and must be reviewed for use on
real instruments. The six retained Python tests qualify this synthetic oracle
contract; they do not supply missing independent real-world price captures.

## Extended calendar and recovery qualification

The 2025 NYSE core reference includes 250 sessions and the separately published
January 9 exceptional closure, three early closes and both DST transitions.
Publisher facts and dates are retained separately from the derived calendar; they
are summaries, not original HTTP captures or proof of observation in 2025. The
2026 announced schedule remains separately versioned. Other venues and years are
not qualified by these examples.

`RecoveryReopenCertificationTests` executes the actual recovery CLI against four
production-schema fixture databases. After a verified backup it overwrites the
Risk header, preserves an incident package, confirms startup rejects the damaged
source without changing it, and restores the good backup into a new directory.
Two fresh production persistence providers initialize successfully; typed native
readers verify exact market and macro versions, and four raw-capture bodies are
reread. The controlled injection is known; a real storage incident's root cause is
still unresolved. This qualifies persistence startup on a fixture, not full host
service restart, deployed inventory completeness or production RPO/RTO approval.

TDD proof: lifecycle red 7/9 failures -> green; catalog-aware selection red 5/5
failures -> green; adjustment eligibility red 6/7 failures -> green; malformed
factor persistence red 4/5 failures -> green; independent arithmetic red -> green.
The current retained certification run replaces the earlier 131-case evidence.

## Final implementation of the ten remaining controls

The ten requirements now have executable artifact-bound comparison contracts in
`qualify-lot2.py`; see LOT2_QUALIFICATION.md for exact schemas and operation. Nineteen
Python cases cover every remaining requirement, positive comparisons, missing or
tampered evidence, the reviewed scope/package lease, and rejection of synthetic or
unreviewed inputs as operational certificates. Runtime source-vintage eligibility,
historical removed-asset resolution, membership-aware coverage and rejection of
unconverted currency/calendar transitions are additionally exercised through real
SQLite stores and the actual stored-research orchestrator.

The provided operational profile is intentionally unpopulated and unapproved.
Retained PR28 incident files are now available and current forensic preservation
and production startup refusal have been validated on the three damaged stores.
The retained DV01 reconstructions do not establish a complete deployed inventory
or independent financial truth. The template's failing intake result is retained
so implementation completion cannot be confused with release qualification. All ten release blockers remain until their operational evidence
passes the exact reviewed scope; no acceptance criterion is waived.


## Retained incident validation

The current forensic CLI accepts a nonempty subset of affected stores; backup
still requires all four specialist domains. TDD: the three-domain incident test
failed on the previous all-domain precondition, then passed with the other fifteen
recovery tests. Empty incident input remains rejected. The retained red/green logs
are in the remediation evidence directory.

Three actual PR28 damaged stores (Macro, News, Risk) match their original archive
manifest and remain unchanged after forensic capture. Three additional manual
NUnit cases confirm current production persistence startup refuses their copies
before creating any other domain stores. These are separate from the 197-case
portable suite. Original incident sidecars and host/storage-health logs were not
included in the delivered archive; this does not establish their absence at the
incident time. The cause is unresolved. No original is repaired or promoted, and
no requirement is upgraded solely on this forensic evidence.
