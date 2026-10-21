# Executed medium/long exploratory resolution

## Source and evidence

Source `56739b264932526d9fb17c78d2ca448c244f6af4` executed in [pilot run 39653220050](https://github.com/dali1919/AlgoTrader/actions/runs/39653220050). The [retained artifact](https://github.com/dali1919/AlgoTrader/actions/runs/39653220050/artifacts/12370946017) ZIP SHA256 is `7611ffba64df70f39aa97fc78e56f0d29fede8dad2f85f180f82aa408d5574ca`; it was downloaded and independently hash-verified.

Local independent recomputation reproduced all retained primary-block proper-score/uncertainty diagnostics for medium/long development and external assets. The complete modelset and all five actual native grouped forecasts matched their evidence hashes. Documentation changes after this source do not redefine the tested experiment.

## What was unblocked

Both new targets passed preparation and actual native fitting with minimum 25 examples in **every** training and calibration class. Four inherited configurations completed without failure per new horizon; short retained its existing 18-configuration study. No failed primary recipe was overwritten.

| Horizon | Selected learned configuration | Classes | Minimum purged training history | Actual development rows / dates | External rows / dates |
|---|---|---:|---:|---:|---:|
| Short, 5 sessions | LightGBM / All50 | 5 | 5 years | 2,253 / 751 | 1,502 / 751 |
| Medium, 63 sessions | LightGBM / All50 | 3 | 5 years | 2,253 / 751 | 1,502 / 751 |
| Long, 252 sessions | Logistic / Core14 | 3 | 4 years | 1,314 / 438 | 876 / 438 |

The medium/long neutral bands remain their original inner cut points, respectively -5% to +5% and -10% to +10%. Strong/ordinary directions were collapsed into named Bearish/Neutral/Bullish targets. Their reduced history and reviewed development windows are explicit research deviations, described in [the profile guide](TECHNICAL_HORIZON_UNBLOCKING.md).

The original five-class medium primary, earlier five-class medium exploratory and ten-year long specification remain blocked. Older historical-data collection returned HTTP 429. The operational resolution is **exploratory three-class fitting and inference**, not fulfillment of the eight/ten-year primary requirements.

## Actual probabilistic results

Skill is `1 - ModelBrier / TrainingFrequencyBrier`. A negative value means the learned candidate is worse than that reference. Each target has its own reference; different class schemas/horizons are not the same prediction task.

| Horizon | Development Brier skill | External-asset Brier skill | External log loss: model / reference |
|---|---:|---:|---:|
| Short | +2.486% | +1.108% | 1.540102 / 1.554035 |
| Medium | **-1.500%** | **-2.962%** | 1.040524 / 1.023834 |
| Long | **-19.518%** | **-9.850%** | 0.821024 / 0.701832 |

The new learned models do **not** demonstrate predictive improvement. Selection ranks the learned configurations; it does not accept an inferior candidate for promotion. Scientific acceptance and automatic promotion remain false.

Medium development's 63-date-block 95% skill interval is [-8.319%, +6.437%]; the external interval is [-7.599%, +1.549%]. The 126-date sensitivity has too few block lengths for an interval under the unchanged eight-block guard. Long has too few 252/504-date block lengths for either interval.

There are only two nonoverlapping annual decision dates in the long diagnostic: six asset observations for development and four for external assets. The long development test contains no Bearish outcomes; that class is trained/calibrated but remains untested in this cohort. `UnsupportedObservedClasses` exposes this. A large overlapping row count cannot replace independent annual history or missing market regimes.

## Grouped native forecasts

`bundle/modelset.json` contains all three intact selected native models. SHA256: `4881b2a5703cad5e784b9d2d479910a518da5a8fdd05022e5e15fdfcaacdef22`.

The native runner issued complete 5/63/252-session forecasts for SPY, QQQ, VGK, EWJ and EWH at the common qualified observation `2026-10-16T20:00:00Z`. Every distribution is normalized and matched its declared five/three/three-class schema. The bundle is published only after these native model-integrity, causal inference and completeness checks pass.

These forecasts were generated retrospectively on 21 October. They are neither current live forecasts nor prospective predictions registered before the observation/outcome. `bundle/bundle-evidence.json` binds each source manifest, profile deviation, modelset and native forecast/input hash. Native forecast filenames are indexed by actual symbol in that file.

## Decision

The training/inference blocker is resolved for the declared data-constrained profiles. Predictive validation remains `NotEstablished`; medium/long learned candidates currently underperform the frequency reference. The stricter primary requirements and prospective evidence remain open. No further class/window/parameter changes were made after inspecting these model scores, and no deployment, trading or scientific success is claimed.
