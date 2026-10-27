# New-issuer feasibility pilot

Follow-up: [retained-source qualification and frozen historical subset](source-qualification/README.md) applies the registered independent accounting replay and all-action policy. It yields 97 supported dates and 1,669 frozen historical rows. The original 106-date feasibility screen and 104-date native-complete subset below remain distinct evidence; none is predictive validation.

This registered, retrospective data screen follows the negative incremental result in PR #54. It does not train models, claim fresh predictive confirmation or promote production artifacts.

## Frozen design

Registration commit: `44fbbd3326b386d605194e3469c6b459f70d2654`, before captures and feature screening. The list has **19 issuers across nine manually assigned broad sectors**, disjoint from the previous twenty-name panel. An initial conversational announcement said twenty; the registered list contains nineteen and is retained without substitution after inspecting coverage. Banks, insurers and real estate are outside this pilot; their accounting comparability requires separate work. Current survivors and present ticker/CIK mappings are not a reconstruction of historical investability or a guarantee that no name appeared in any earlier research.

The registered screen requires at least fifteen names across six sectors on sixty monthly dates before proceeding to independent qualification. This is a minimum feasibility threshold, not a statistical power calculation or permission to train. Monthly decision anchors use ORCL session dates. Prices are requested from October 2004 through October 16, 2026; feature screening starts in 2006 and ends in June 2026. The earlier start request does not imply usable fundamentals since 2006.

## Retained inputs and screen

Inputs are SEC's official company-ticker index, issuer companyfacts and Yahoo daily OHLC/adjusted-close/distribution captures. An input manifest binds raw bytes and capture times. Validate current symbol/CIK identity, market currency, ordered sessions, finite coherent OHLC and requested endpoint coverage. Historical listing/exit histories and an independent exchange calendar remain unqualified.

An independent Python reconstruction evaluates RevenueYoY, NetMargin, CfoToAssets and Accruals at each monthly decision. Eligible filing dates become available after next local midnight in New York, strictly before the decision. Future amendments cannot replace past known values. Prefer available annual flows, otherwise require a continuous nonoverlapping four-quarter cover; derive discrete flows from eligible cumulative flows. Continuing/discontinued cash flows may combine only within the same accession. Use coherent year-ago periods and current/prior asset means, with a maximum 180-day revenue-period age.

**This is not established native feature parity.** Tag precedence, period selection, fiscal calendars and derived cash-flow dependencies require independent comparison against the current .NET builder before these outputs become learning inputs. Later-observed SEC facts remain a historical reconstruction, not observed historical ingestion.

Cash dividends use the retained split-adjusted quote basis, with entry ex-date excluded. Vendor adjusted-close factor jumps are checked at the inherited fixed log tolerance 2e-5. Noninteger or outside-1..10 vendor split ratios and capital-gain distributions require review; conventional ratios are not independently certified by that heuristic. Past anomalies exclude a decision-eligible issuer. A future anomaly on any admitted issuer invalidates the whole monthly date for support; it must not simply remove that name and improve the benchmark. Cash returns are diagnostics only: no ranking target, fit or benchmark is optimized here.

## Reproduce

Retained inputs require `manifest.json`, `identities.json`, and each symbol's `companyfacts.json` and `chart.json`. Acquisition metadata and errors remain in the evidence dossier; do not replace a failed symbol silently.

```bash
python3 -m unittest discover -s scripts/tests -p test_new_panel_pilot.py -v
python3 scripts/audit-new-panel-pilot.py \
  research/new-panel-pilot/protocol.v1.json RETAINED_INPUT_DIRECTORY NEW_OUTPUT_DIRECTORY
```

Stdlib-only Python 3.12, no new production dependency. The output directory must not exist. Reports distinguish incomplete/stale fundamentals, absent price windows and action/factor reviews, retain all issuer/date rows, and report whole-date support. A passing support screen means only that independent source/formula checks, native feature parity, historical-membership limitations and a frozen next campaign must be addressed. No model training or activation is authorized by its output.

## Executed screen and decision

All nineteen SEC/market pairs were captured, with official current CIK/ticker checks and no failed symbol. Each retained market series contains 5,546 sessions from 2004-10-01 to 2026-10-16. Four-variable screening covers 4,674 issuer/date rows across 246 month ends (2006-01 to 2026-06).

The registered support gate passes on **106 monthly dates**, meeting at least fifteen names and six sectors with all admitted outcomes passing the screen. The first is 2010-08 and the last 2026-06, **not a continuous qualified interval**. Support by subperiod: 2006–2008 0/36 dates; 2009–2011 14/36; 2012–2017 6/72; 2018–2023 56/72; 2024–2026H1 30/30. These are data-support counts, not independent economic sample sizes or model test results.

Raw row statuses: 816 missing revenue, 818 incomplete coherent flows/assets, 92 stale periods, two invalid denominators, 39 historical action/factor reviews, nine future action reviews and 2,898 passing issuer-level screens. Those 2,898 rows are **not an admitted learning dataset**: whole-date invalidation and subsequent independent qualification still apply. No unexplained adjusted-close factor jumps exceeded the fixed tolerance. Nonstandard vendor actions occur in COP, MRK, KMB, VZ and T. Conventional actions and historical membership remain incompletely qualified.

Nine monthly dates are invalidated by a future action on an otherwise admitted member: 2012-02/03/04, 2021-03/04/05 and 2022-01/02/03. This exclusion is retrospective and must never be advertised as an executable ex-ante selection policy.

Independent checks replay 2,898 cash-return diagnostics with log wealth (maximum absolute error below 1.8e-15), confirm identical nineteen-issuer session calendars and reconstruct all 246 monthly memberships and support counts. The native fundamental feature calculations are **not yet independently verified**. Nine unit tests pass, covering publication boundary/DST, future restatements, annual/quarter flows, coherent ratios/staleness, cash entitlement, action flags and whole-date gate failure. The whole-date test was observed failing before the fix. Integrity hardening did not change any numerical screen output.

**Decision: proceed to independent qualification and native feature parity, not training or expansion yet.** The preliminary panel is feasible under the stated conditional rules. The historical fundamental gap persists; do not represent the requested 2006 start as complete learning coverage. No model, prospective holdout or prediction has been validated or activated.

## Native replay follow-up

The follow-up executes the current repository SEC parser, as-of reader, flow normalizer and feature builder directly through a dependency-free research harness. The harness links the actual source files; it does not reproduce their formulas. It verifies capture hashes, validates native snapshot identities and availability, and emits every requested observation. Production sources, serving, the frozen pilot protocol and original screen are unchanged.

Across all 4,674 issuer/month decisions, 2,928 observations have all four features in both implementations with zero maximum numerical difference; 1,728 are incomplete in both. Another 18 are complete only in Python, all SHW between July 2012 and January 2014. The native builder accepts candidate quarter lengths through 125 days, while the independent feasibility reconstruction uses 105. Retained SHW records contain competing period boundaries, including 121-day periods ending in December; the native continuous-quarter selector conservatively leaves affected ratios missing. This is a completeness discrepancy, not a numerical gain or a reason to loosen the production selector.

Keep every discrepant row in the audit ledger. For a candidate support calculation only, remove any original decision-eligible member without four matching, native-complete features, using information available at that decision. Preserve every inherited whole-date future-action quarantine even when removing such a member. This reduces supported dates from 106 to **104**: July 2012 and April 2013 fall from fifteen to fourteen names. No replacement issuer is introduced. All nine future-action date quarantines remain. The original registered result stays 106; the new 104 is explicitly the native-complete subset, not a rewritten registration or frozen learning panel.

Native dependency availability is checked on 82,452 references. This is not an independent replay of each underlying raw/derived accounting dependency, an independent vendor certification or historical membership reconstruction. Those source/formula checks and corporate-action qualification remain the next gate. The full original panel does **not** pass complete-feature parity; the matching subset passes a conditional support screen. No training or activation occurs.

```bash
python3 -m unittest discover -s scripts/tests -p 'test_new_panel*.py' -v
python3 scripts/verify-new-panel-native.py \
  research/new-panel-pilot/protocol.v1.json RETAINED_INPUT_DIRECTORY NEW_OUTPUT_DIRECTORY
```

Requires Python 3.12 and .NET 8 SDK. `DOTNET_HOST_PATH` or `--dotnet` selects the local host. The output directory must not exist. Results bind protocol, input identities/captures, source files, requests, native snapshots and parity ledger by SHA-256. Compact executed results are in `native-results/`; the evidence archive retains all native snapshots and row-level comparisons. Twenty local tests pass (nine inherited feasibility controls, seven parity/support controls and four real native boundary/integrity tests). TDD red logs precede implementation for both the harness/comparator and preservation of whole-date quarantines. The eleven pre-follow-up CI workflows passed on `21756dc5da1b7ce526a0b4463bc9b08085aed6c3`; the follow-up head must be checked separately.
