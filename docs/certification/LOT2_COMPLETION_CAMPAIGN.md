# Lot 2 completion campaign — 2026-10-19

> Historical campaign record. Read [current Lot 1/Lot 2 status](README.md) first. The later retained Yahoo reference rule adjudicated all 933 raw-close differences for the declared reconstruction scope, and Windows issued the scoped reference-deployment certificate. Earlier counts, unresolved price statements and local/Windows execution limitations below are not the latest scoped verdict. The separate global qualification remains ungranted.

## Executed current-corpus checks

The scope remains ten instruments, 2016-01-01 through 2026-10-16,
HistoricalReconstruction with current captured source versions. This is a fixed
ex-post sample, not a historical index constituent or survivorship-free universe.

The previously qualified 27,130 raw closes and 933 resolved provider conflicts
remain valid under the explicit Twelve Data + Yahoo rule. This campaign does not
replace the strict default selector or change any financial tolerance.

The retained Alpaca calendar was re-derived from its original hashed response.
An independently implemented `exchange_calendars==4.13.2` XNYS schedule agrees on
all 3,942 dates, 2,713 regular/short sessions and 21 half sessions. Both opening
and closing UTC instants were compared, including DST. There are zero differences.
This establishes corroboration of the core schedule, not original exchange
publication/revision provenance, other-venue qualification or intraday halt history.

Yahoo's original hashed responses yielded 519 action-session rows and 27,130
current adjustment-factor rows. Dividend amounts are restored to historical share
units by reversing later splits. Same-session split/cash uses pre-event shares.
Adj Close is retained with its quoted-to-adjusted factor and original capture
hash. It is not used as a substitute for the separate gross event-close
reinvestment convention. No publication timestamp or pre-capture availability is
invented. GLD has no split/cash event in this captured inventory; this is not an
issuer completeness assertion.

| Symbol | Splits in capture | Cash sessions | Current factor rows |
| --- | ---: | ---: | ---: |
| AAPL | 1 | 43 | 2,713 |
| XOM | 0 | 43 | 2,713 |
| SPY | 0 | 43 | 2,713 |
| QQQ | 0 | 43 | 2,713 |
| VGK | 0 | 44 | 2,713 |
| EWJ | 1 | 21 | 2,713 |
| EWH | 0 | 22 | 2,713 |
| SHY | 0 | 129 | 2,713 |
| TLT | 0 | 129 | 2,713 |
| GLD | 0 | 0 | 2,713 |

Three new original publisher pages were captured successfully. The iShares SEC
Form 497 dated October 14, 2016 corroborates EWJ's 1-for-4 reverse split, with
split-adjusted trading from November 7, 2016. ICE and Nasdaq releases corroborate
the December 5, 2018 and January 9, 2025 mourning closures respectively. These
specific facts do not establish the completeness of all issuer distributions or
annual exchange announcements. Original bytes and capture receipts are retained
in the data archive identified by `evidence/lot2/completion-audit/archive.json`.

## Reproduce

```sh
python3 -m pip install -r scripts/requirements-lot2-completion.txt
python3 scripts/lot2_completion_audit.py \
  --configuration docs/certification/LOT2_PROVIDERS.json \
  --captures /evidence/yahoo-reference \
  --output /evidence/new-completion-run
PYTHONPATH=scripts python3 -m unittest discover -s scripts/tests
python3 scripts/verify-lot2-certification.py --check
python3 scripts/qualify-lot2.py \
  docs/certification/evidence/lot2/compatible-scope/qualification-profile.json \
  --preflight --output /evidence/preflight.json
```

The campaign requires a new output directory and returns 2 deliberately: evidence
preparation cannot issue a certificate. The ordinary offline CI does not import or
install the optional calendar package. Six new boundary tests and all 147 Python
tests pass. Global traceability remains 44 requirements / 304 mapped passing cases /
10 P0 blockers / NotCertified. New evidence is supplemental to those mapped cases.
No production C# behavior changes in this increment.

## Exact closing work

| IDs | Retained now | Still required for acceptance |
| --- | --- | --- |
| DBR-006 | Current native catalog and stable IDs | Complete independently sourced listing/delisting/ticker identity intervals for the exact sample |
| DBR-007 | Fixed sample scope is explicit | Qualification contract requires historical independent membership announcements; fixed ex-post selection cannot be relabeled as historical membership |
| DBR-015/016 | All captured action rows; EWJ issuer split corroboration; raw prices | Complete issuer action references and actual adjusted economic-return series compared to the declared independent oracle; explicitly establish empty action inventories |
| DBR-017 | All 27,130 current factor observations bound to original capture hashes | Operational factor claim with authentic source chronology and independent factor comparison; current captures cannot satisfy historical-as-known eligibility |
| DBR-018 | Separate Yahoo raw-close qualification passes | Bind this scoped result into the global claim without changing its vendor-EOD definition or requiring incompatible Alpaca closes |
| DBR-023/026 | Complete core-session corroboration, two exceptional closure publications | Original exchange calendar publications/revisions and actual venue mapping for the entire reviewed interval |
| DBR-070 | CI recovery fixtures and actual market-only Linux restore | Entire deployed Windows database/content inventory, approved RPO/RTO and measured application/native-input restart receipt |
| DBR-074 | Preserved original PR28 corrupt database hashes, cause unresolved | Full operational recovery above plus original host/workload/storage logs or truthful unavailability reasons, and retained unresolved tracking |

Each claim must bind retained artifacts and exact reviewed scope. A digest is not
source authority, an approval or evidence of an application restart. Populate and
review the existing operational profile only after those comparisons are real.

## Windows operational handoff

The execution environment for this campaign is Linux. No deployed Windows host,
service configuration, full deployed corpus or approved recovery budgets are
available here. CI Windows is a controlled test environment. It does not provide
access to the actual installation. Do not treat the following as an executed drill.

The deployment owner must supply:

1. The absolute Windows deployment directory and exported non-secret effective
   database/content paths, including all specialist, legacy, research, historical
   and trading stores actually in use. Supply service/application identities and
   their normal startup/health/native-read commands; omit credentials.
2. A disposable restoration destination and an isolation configuration that points
   every restarted application at the restored copies, including external content.
3. The approved maximum data-loss and end-to-end recovery durations in seconds,
   with the approver identified. No example budget is silently approved.
4. The incident originals/sidecars and original logs where available, or explicit
   unavailability reasons, with an unresolved-incident tracking reference.

Stop application and content writers through the deployment's usual procedure.
Run the existing standard-library tooling from a checkout of this PR. The JSON
configuration takes `Databases` and optional `ContentRoots` path maps, as specified
in LOT2_REMEDIATION.md. Use a new package/destination each time:

```powershell
python scripts/manage-sqlite-recovery.py backup `
  --configuration C:\Lot2Evidence\recovery.json `
  --destination C:\Lot2Evidence\backup-001 --writers-stopped

# Define these from the explicitly approved operational budgets.
# $ApprovedRpoSeconds = ...
# $ApprovedRtoSeconds = ...
python scripts/manage-sqlite-recovery.py restore `
  --backup C:\Lot2Evidence\backup-001 `
  --destination C:\Lot2Evidence\restored-001 `
  --rpo-seconds $ApprovedRpoSeconds --rto-seconds $ApprovedRtoSeconds
```

Check each process exit code before continuing. Preserve the tool reports and
sealed manifest. Start the real applications against isolated restored paths,
record startup/health logs, and read native immutable versions through actual
application repositories/APIs before and after recovery. Record
`BackupManifestSha256`, nonempty `NativeInputsBefore`/`NativeInputsAfter`,
`ServicesStarted`, `DataLossSeconds`, `RestoreSeconds`, `StartupSeconds` and
`NativeVerificationSeconds` from measurements. The end-to-end sum must fit the
approved recovery budget. Do not fill a receipt from expected values or merely
from SELECT row counts. Preserve incident originals; do not repair them in place.

Finally populate the ten original operational claims and artifact SHA-256s, run
preflight, review the exact scope/package, and run the normal qualification command.
Only an Operational result with `ReleaseEligible=true` closes global Lot 2.
