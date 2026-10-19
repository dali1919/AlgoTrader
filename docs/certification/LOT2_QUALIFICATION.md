# Lot 2 executable qualification

> Current decision: [Lot 2 is certified for its declared reference scope](README.md), including the retained market corpus and actual Windows WAL recovery. The NotCertified/global operational-intake statements in this document concern the separate global gate or earlier campaign stage. They are not a blocker to using the accepted retrospective R&D scope and do not require recollecting its evidence.

All ten remaining requirements now have an executable qualification contract.
Implementation completion is distinct from operational qualification. The verifier
never downloads facts, fabricates an incident, runs commands from an evidence file,
or converts synthetic results into a release certificate.

## Run

Copy `LOT2_QUALIFICATION_PROFILE.template.json` into the actual evidence directory.
Its initial scope mirrors the eight default configured ETF instruments and the
2015-01-01 history start. Adjust it to the real deployment before review; it is not
an approved production scope. Record delisted/removed instruments in that scope
when they belong to the intended historical universe.

```sh
python3 scripts/qualify-lot2.py /evidence/profile.json --review-digests
python3 scripts/qualify-lot2.py /evidence/profile.json --output /evidence/result.json
```

Exit 0 means all ten contracts passed for an approved Operational package; exit 2
means failed/missing requirement evidence or a Synthetic package; exit 1 means an
invalid/unreviewed input profile. The machine-readable report always states whether
release is eligible. The supplied unpopulated template must be rejected.

The review must identify `ApprovedBy`, `ApprovedAtUtc`, `ScopeSha256` and
`PackageSha256` under `Review`. Digests bind the exact scope, artifact hashes and
claim bindings. Printing digests is not approval. Authority of sources, completeness
of the declared deployed inventory and authenticity of measured startup receipts
remain review inputs; a hash alone cannot establish these facts.

`Artifacts` maps stable names to `Path` and lowercase `Sha256`. Independent facts
also require `Independent: true`, `Publisher`, HTTPS `Url`, `PublishedAtUtc` and
`CapturedAtUtc`. Retain original publisher captures as artifacts; retain derived
fact JSON separately and document extraction/review. Paths are confined to the
package root, including symlink resolution. JSON artifacts are limited to 16 MiB;
raw captures are streamed for checksum verification without JSON interpretation.
`Evidence` binds each requirement to its claim JSON artifact name.

## Requirement contracts

| Requirement | Claim payload and recomputed comparison |
|---|---|
| DBR-006 | `Observed`, `Reference`: artifact names for complete instrument lifecycle lists. Rows contain `InstrumentId`, `Symbol`, `TradableFrom`, exclusive nullable `TradableUntil`. Identities, dates and inventory must agree with a separate independent reference. |
| DBR-007 | `Observed`, `Reference`: dated membership rows containing `InstrumentId`, `UniverseId`, inclusive `From`, exclusive nullable `To`. Rows may bind `SourceArtifact` to each original announcement, distinct from a later reference compilation. `EffectiveAtUtc` defaults to From at UTC midnight; same-day announcements require the precise effective instant. StrictObservedAsOf also requires capture by that instant. Intervals are clipped/merged for the reviewed window and compared; overlaps and references published after effective membership are rejected. |
| DBR-015/016 | `Documents`: per-instrument return-oracle JSON artifacts; `IndependentActions`: independent complete action inventory rows `{InstrumentId, Actions}`. Every exchange session must be priced, action lists must match exactly and retained source hashes/timestamps must match the oracle input. Split, dividend, reinvestment and FX arithmetic is recomputed. Explicit `NoSplitsInReviewedWindow` / `NoDividendsInReviewedWindow` is required when a reviewed inventory is empty. |
| DBR-017 | `Versions`, `IndependentFactors`, `CutoffUtc`, `KnownByUtc`, `ExpectedEligibleVersionIds`. Per-instrument rows contain `VersionId`, `FactorVersionId`, `PublishedAtUtc`, `CapturedAtUtc`, `AdjustedClose`. All immutable revisions must match independent retained factors; duplicate/overwritten versions and future eligibility are rejected. |
| DBR-018 | `Observed`, `Reference`: aligned rows `{InstrumentId, Session, Provider, Currency, BarSize, Adjustment, Close}`; `ReviewedTolerances` maps instruments to `{AbsoluteTolerance, RelativeTolerance, ReviewedBy}`. Different providers, equal conventions and complete independently known exchange sessions are mandatory. Unresolved discrepancies fail qualification. |
| DBR-023/026 | `Observed`, `Reference`: calendar arrays `{CalendarId, TimeZoneId, Days}`. Each day has `Date`, `OpenUtc`, `CloseUtc`, `ClosureReason`. Every calendar/date in Scope must be explicit. UTC instants, local dates, holidays, exceptional closures and half sessions are compared against independent facts. |
| DBR-070 | `BackupDirectory`, `RestoredDirectory`, `RequiredDatabases`, nonempty `RequiredServices`, `Receipt`, `MaximumDataLossSeconds`, `MaximumRecoverySeconds`, `ApprovedBy`. Verified sealed backup packages, actual restored SQLite schemas/rows/FKs/integrity, external files and native source hashes must match. RTO includes restore + startup + native verification. |
| DBR-074 | `IncidentDirectory`, `RecoveryEvidence` (artifact name of a DBR-070 claim), evidence artifacts `Workload`, `HostLogs`, `StorageHealth`, or explicit `UnavailableEvidenceReasons` for missing items. Sealed original files are rehashed. `UnresolvedTrackingId` is mandatory when the retained root cause is `Unresolved`; safe recovery must independently pass. |

`Scope.InstrumentCalendars` must map every instrument to a calendar for price and
return completeness. Return documents use the convention and fields documented in
LOT2_REMEDIATION.md plus `CoverageFrom` / `CoverageTo` matching the reviewed scope.
The corporate-action inventory uses the identical action records, including source
version and SHA-256, to prevent omitted distributions or splits.

A recovery receipt declares `BackupManifestSha256`, `NativeInputsBefore`,
`NativeInputsAfter`, `ServicesStarted`, `DataLossSeconds`, `RestoreSeconds`,
`StartupSeconds`, `NativeVerificationSeconds`. Native input records contain
`Domain`, `Kind`, `VersionId`, `ContentSha256`; allowed kinds are Market, Macro,
Filing, News and Capture. The verifier queries the corresponding immutable source
rows in the restored specialist databases. The receipt must come from actual
application initialization/native reads for the declared deployment. Existing
controlled-corruption tests demonstrate production persistence initialization and
native reads but do not assert an operational service receipt.

## Runtime safeguards

Catalogs and calendars may retain `ReferenceSources` with version, publisher, URL,
SHA-256, publication/capture instants and inclusive From/To coverage. Metadata is
validated at storage boundaries and canonicalized before hashing. A future source
dependency is rejected even when another source covers the same dates.

Stored research requests may set `RequireQualifiedReferences: true`. This requires
complete independently declared source windows, a supplied catalog/calendar store,
explicit numeric reconciliation policies and complete market coverage. The policy
version is retained in the input manifest/hash. This is source-eligibility
verification, not a substitute for this operational evidence gate.

A historical asset can now be reconstructed from a dated catalog after removal
from current configuration. Expected market sessions respect membership gaps and
instrument lifetimes; observed rows outside those windows still fail closed.
Currency/calendar changes across historical bindings require an explicit conversion
or roll policy and are rejected rather than treated as a continuous price series.

## Current completion boundary

The executable mechanisms and their synthetic tests are implemented for all ten
IDs. Retained PR28 and DV01 QA archives have now been located. The three damaged
PR28 databases have been verified against their archive manifest and preserved by
the current forensic tool. Current production persistence startup rejects copies
of all three without changing their bytes or creating the other domain databases.
See `evidence/lot2/remediation/retained-incident.json` and the three-case NUnit proof.
The manual harness requires the retained corpus explicitly and is separate from
the 197-case portable certification suite. The original database files remain
quarantined; the corruption root cause remains unresolved.

The DV01 archive also contains healthy reconstructions, but its Risk/Historical
capacity data are synthetic and Macro series identification has provenance limits.
Availability of these archives does not establish independent financial truth,
complete deployed inventory, full host restart, or approved production RPO/RTO.
Those qualifications remain open. The operational template is unapproved and the
global certificate remains blocked. Evidence is accepted only for its exact
reviewed scope, never for an untested instrument, venue or year.

## Readiness inspection before review

```sh
python3 scripts/qualify-lot2.py /evidence/profile.json --preflight --output /evidence/preflight.json
```

Preflight reports all ten requirement outcomes and checks every declared artifact,
including unused files, before review is available. It preserves the original
profile and its scope/package digests. It always returns exit 2 and
`ReleaseEligible=false`, even when comparisons pass. `ReadyForReview` means the
mechanical evidence is complete; source authority and actual deployment still
require review. Normal qualification retains its exact-package approval gate.

DBR-018 rows must now include `CloseConvention`, with the same known value on both
sides: `ExchangeEndOfDay`, `ConsolidatedDaily` or `PrimaryExchangeAuction`. Missing,
unknown and differing definitions fail even at equal prices. The enum matches the
native financial selection policy; assigning a convention is not proof of it.
Adjusted-factor rows and operational approvals cannot be dated in the future.

A separate explicit Yahoo vendor-EOD raw-price rule is now available for the
current-vintage HistoricalReconstruction scope. See
[LOT2_YAHOO_REFERENCE_QUALIFICATION.md](LOT2_YAHOO_REFERENCE_QUALIFICATION.md).
Its two-source financial pair is Twelve Data plus retained Yahoo captures; Alpaca
remains a distinct consolidated-close diagnostic. Its scoped price result does
not automatically approve or populate this global operational intake.
