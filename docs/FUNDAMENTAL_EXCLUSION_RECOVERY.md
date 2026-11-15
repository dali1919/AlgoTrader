# Source-bound fundamental exclusion recovery

Incomplete quarterly disclosure in a retained API response can hide usable published data. In addition, requiring four separate quarters rejects valid trailing-year calculations, and requiring asset and liability rollups in one XBRL role rejects some explicitly reconcilable balance sheets. This increment adds bounded recovery paths without imputing missing values or changing the borrowing-only v2 definition.

## Trailing flows

`CorporateFeatureBuilder` keeps its existing reported-annual and continuous-four-quarter paths. Only when those paths cannot supply a flow does it try:

`previous fiscal year + current fiscal YTD - comparable prior fiscal YTD`.

All three inputs must be reported, eligible source facts of the same issuer, concept and USD unit. The annual period must end immediately before the current fiscal start; the comparable cumulative period must start at the annual fiscal start. Comparable elapsed durations may differ by at most eight days for leap/52–53-week calendars, and the resulting trailing duration must remain within the existing 350–380-day contract. Competing bridges, missing components, future/unobserved inputs and nonfinite results are refused. Every component remains in snapshot dependencies. Previously complete calculation paths keep their values and identities.

## Split balance-sheet roles

The existing same-role qualification path remains first and unchanged. Only if no complete asset/liability role exists, and a source-bound consolidated instance is available, can a liabilities/equity root borrow definitions for standard structural liability parents from other roles in the same filing and calculation arcrole.

Every alternative definition of an imported structural parent must have exactly the same children and weights. The main-instance values must still satisfy asset/equity reconciliation, explicit current/noncurrent borrowing support, arithmetic accuracy, nonnegative unit contributions, disjointness and the existing lease/custom-concept rules. Missing, conflicting or ambiguous branches fail. The source reason records imported roles. Existing qualified debt proofs remain unchanged; this is not whole-statement certification or permission to reinterpret `DebtCurrent` as borrowing-only.

## Missing API facts: opt-in filing source

The additional tools use actual publisher facts, not inferred proxies:

```sh
python scripts/collect-sec-filing-supplements.py sources.json new-captures --through 2026-10-28 --symbols EIX
python scripts/sec-filing-facts.py sources.json new-captures/filings.json new-derived-inputs
dotnet research/fundamental-qualification/Runner/bin/Release/net8.0/FundamentalCoverage.Runner.dll new-derived-inputs/inputs-with-proofs.json sessions.json new-intervals.jsonl
```

`sources.json` uses the existing source/cik/path/hash/observation and calculation-manifest fields. Capture is opt-in, limited to two requests per second, and leaves default collectors/request counts unchanged. Publication comes from exact SEC submissions metadata; the latest eligible report period is selected before model outcomes are involved.

The derived source is explicitly marked `SEC-bound-filing-augmentation-v1`. Its retained original response, public filing metadata and extracted instance are hash-bound. Only main-issuer, nondimensional, USD facts in the standard US-GAAP namespace are considered. Reported precision resolves consistent duplicates; contradictory values, nil/numeric conflicts, currency lookalikes, issuer/filing mismatches, unsupported accuracy, unsafe paths and API/instance conflicts are rejected. Existing API facts are checked and preserved rather than silently replaced.

The tool retains original source bytes, creates a new calculation-manifest binding for the derived source, preserves source observation times and emits an input directly consumable by the native qualification runner. It never edits the parent manifest. Partial failures do not publish a complete `inputs-with-proofs.json`. Filing dates control reconstructed availability; actual observation times are never backdated. The tool does not admit an equity, qualify a corporate event, fit a model or activate prediction/trading.

## Retained-data execution, 15 November 2026

The private reproduction dossier binds the original producer `cb50ea1102eafc243d463c2c4ed4a2021b9fc4a0`, all source hashes, native outputs and failed/successful checks.

- Source-only fixes recover 521 complete issuer-sessions across CHD 74, EIX 65, SHW 213, TAP 58 and WDC 111. All 55,784 already-complete issuer-sessions of the 37-issuer scope, every previously populated factor value and 2,154 qualified debt interval bindings are preserved.
- The official filing recovery adds 1,196 directly traceable monetary facts across three issuers. EIX gains another 23 joint decisions. Forty existing EIX factor vectors update to the newly available actual filing; these data revisions are separately identified, not described as unchanged historical inputs.
- Native replay of all 29 reviewed market scopes reproduces the original 52,445 joint observations per horizon, then produces 52,989 (+544). All original keys, technical coordinates, prices and labels are retained. Only the declared source refresh updates those 40 fundamental vectors and their lineage.
- Last-session common breadth grows from 15 to 17: TAP and EIX recover. Twenty of the 22 originally excluded names remain unadmitted at that session. Published evidence is still insufficient for the remaining borrowing scopes, revenue/operating-income semantics or successor-security continuity. They are not promoted through fallback rules.

No predictive improvement, economic PnL, prospective validation, broader certificate or production activation follows from these data recoveries. The inspected corpus remains `HistoricalReconstruction`; original certificates and old results retain their scopes.

The new tests belong to the existing fundamental unit suite. A focused local source-control harness additionally runs the retained SEC boundary cases; no overlapping workflow or weaker coverage threshold is introduced. Local validation includes meaningful failing-before/passing-after tests, native real-data replays, independent source-value checks and unchanged-field assertions. Repository-wide coverage and exact-head CI must still pass before merge.
