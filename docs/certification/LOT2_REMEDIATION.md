# Lot 2 engineering remediation

This increment fixes the stale DBR-004 disposition, adds configurable numeric provider reconciliation to the actual stored-market research path, rejects ambiguous equal-capture revisions, retains an independently sourced announced NYSE 2026 calendar, and provides offline recovery/incident tooling. It does not issue a complete financial certificate.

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

Scope is the announced NYSE core-equities schedule for 2026. It is not an actual-session/unscheduled-halt history, coverage of other venues/years or proof that the local system observed those publications before their retained capture date. DBR-023/026 therefore remain only partially qualified.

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
