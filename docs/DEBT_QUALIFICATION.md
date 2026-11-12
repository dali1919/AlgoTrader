# Corporate debt qualification

All corporate debt features use `SEC-BalanceSheet-DisjointDebt-v2`. This is an accounting admission rule, not an issuer allowlist or a vendor accuracy certificate. It covers USD SEC US-GAAP 10-K/10-Q filings and amendments. Unsupported statements, units, mixed scopes and missing proof remain quarantined.

## Canonical definition and evidence

`DebtToAssets` uses explicitly reported current borrowing plus explicitly reported noncurrent borrowing from the same consolidated, instant balance-sheet context and filing as assets. Operating/finance leases are outside this borrowing-only definition. A known borrowing aggregate containing lease descendants must be decomposed into reconciled, disjoint borrowing children. A maturity reported in a note is not added to an aggregate already reported on the balance sheet.

`DebtCurrent` is explicitly lease-inclusive in the SEC taxonomy description. A leaf with that name is not a borrowing-only amount, even if no lease descendant is reported. Require a reconciled decomposition into disjoint borrowing and lease children; otherwise quarantine it. An undisclosed lease amount is not zero. `LongTermNotesPayable` explicitly excludes the current portion and is classified as noncurrent even without a `Noncurrent` name suffix; `ConvertibleDebtNoncurrent` is also an explicitly noncurrent borrowing concept. Both retain the same filing, context, reconciliation, sign and overlap controls. Retained [SEC CompanyFacts metadata](https://data.sec.gov/api/xbrl/companyfacts/CIK0000318154.json) supplies these standard definitions; filing evidence still determines the actual partition.

Calculation networks establish the partition; issuer-specific tag lists and accession-only approvals do not. Effective XBRL relationships are combined across links sharing the extended-link role and arcrole. Prohibitions and priorities apply to equivalent relationships across that whole base set. Non-exempt attributes, including numeric weight/order and default order, distinguish relationships; a higher priority cannot hide a different surviving weight. The bounded reader follows [XBRL 2.1 sections 3.5.3.9.7.3–5](https://www.xbrl.org/specification/xbrl-2.1/rec-2003-12-31/xbrl-2.1-rec-2003-12-31%2Bcorrected-errata-2013-02-20.html) for these controls. XBRL 2.1 and Calculation 1.1 remain separate networks. Cycles, overlapping descendants, incompatible statement networks, unsupported custom liability leaves and mixed debt/lease amounts are rejected. Explicit reported zero is valid; absence is never zero.

Retain CompanyFacts bytes, exact filing index, calculation XML and consolidated instance XML with SHA-256, CIK/accession, exact SEC URL and observation time. Instance facts require nondimensional consolidated instant contexts, USD, compatible numeric accuracy, and no conflicting duplicates. Reported rounding intervals can explain a reconciliation difference; they do not alter reported debt. Finite precision without decimals is unsupported and fails closed. A CompanyFacts-only resolution uses exact arithmetic and cannot override an available incompatible instance.

An unbound standard non-debt caption may leave part of the statement reconciliation unavailable. Such cases carry `QualifiedReportedDebtPartition;UnboundNonDebt:...`: only the directly reported disjoint debt partition is qualified. No residual is solved and no full-statement certification is implied. A missing/custom/ambiguous debt branch still blocks qualification.

For a mixed debt/lease leaf on the balance sheet, a retained debt-note calculation can provide a supplemental partition of that exact concept. This bounded extension requires a consolidated instance: the same filing, period, nondimensional USD facts and calculation arcrole, at least two directly reported standard borrowing leaves, unit positive weights, no nested note arithmetic, and reconciliation within reported accuracy. Every surviving note decomposition of that concept must agree. The balance-sheet walk still enforces current/noncurrent scope, disjointness and CompanyFacts conflicts. Only the children enter debt once; the mixed parent is not added. Supplemental roles are retained in the qualification reason and the complete calculation/instance hashes remain bound to the proof. Missing children, custom concepts, lease-inclusive children, conflicting alternatives and CompanyFacts-only evidence remain quarantined. This adds a proof route under the existing borrowing-only v2 definition; it does not relabel old receipts.

## Admission and revisions

The parser emits a `DebtQualificationV2` marker for each assets filing/period and emits `Debt` only for accepted partitions. Debt and its marker share issuer, period, accession and evidence identity. An unqualified newer filing revokes the older debt for that period. The builder checks the marker; snapshots verify matching assets and the computed ratio. Preprocessing, training and inference reject unqualified selected debt before median imputation. Legacy `DebtQualification` markers cannot satisfy v2 admission, including a legacy snapshot resealed with a valid content ID. V1 study rows are also rejected. Change the shared policy and marker revision together when an admission correction invalidates earlier proofs. Rebuild from retained raw sources under v2; do not relabel old proofs or historical model artifacts as current-qualified.

The comparison-study loader, native corporate study, native source replay and coverage runner use the shared evidence loader/resolver. Transport manifests use `debtCalculationManifestPath` and `debtCalculationManifestSha256`. The native replay cache includes both evidence identities. A complete nine-factor study row requires `debtQualificationPolicy` and a 64-hex `debtQualificationSha256` copied from its replay interval; older complete numeric rows are not sufficient. Rebuild the cohort from fresh intervals and register the new study before fitting. Historical results, frozen producer sources and their receipts remain immutable; source migrations describe current changes explicitly.

## Capture and offline qualification

Calculation relationships may be embedded in a filing's XML Schema instead of a separate `_cal.xml` linkbase. When no standalone calculation linkbase is listed, the collector accepts one unambiguous local `.xsd` only if its retained bytes are an XML Schema containing explicit calculation networks. The native resolver accepts that exact SEC filing-bound schema as a calculation container, validates its schema root, and applies the same disjointness, reconciliation, issuer, hash and observation controls. An XSD without usable calculation relationships cannot qualify debt. Instance URLs remain `.xml` only. Existing blocked receipts are preserved; fresh captures must be explicitly bound rather than relabelled as previously accepted evidence.

Each input declares `symbol`, ten-digit `cik`, `path`, `sha256` and `observedAt` for retained CompanyFacts. Capture uses at most eight requests per second and preserves unavailable-source dispositions. Interrupted HTTP bodies receive bounded retries; exhausted retries remain blocked rather than terminating the entire collection campaign:

```bash
python3 scripts/collect-debt-calculations.py inputs.json captures

dotnet run --project research/fundamental-qualification/Runner/FundamentalCoverage.Runner.csproj -c Release -- \
  captures/inputs-with-calculations.json sessions.json new-intervals.jsonl
```

Keep captures and outputs together, replacing machine-local paths explicitly when relocating them. The output includes an accession/period resolution ledger, complete/missing intervals, qualification policy and evidence identity. Verify all source hashes and all issuer dispositions. Compare the other eight ratios against the retained baseline, report coverage gains and losses, and keep failed inputs visible. Never edit old artifacts to make them match a new policy.

Publication uses the conservative next New York date boundary. Qualification cannot precede the latest actual source observation under strict observed-as-of mode. Current captures can support historical reconstruction only when explicitly declared; they do not establish historically observed factor vintages, an investable historical universe, predictive improvement or trading readiness.


