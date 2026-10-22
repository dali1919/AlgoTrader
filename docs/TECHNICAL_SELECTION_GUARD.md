# Chronological probability selection and reference fallback

## Problem and scope

The initial medium/long exploratory models underperformed their past-frequency references. Retrospective inversion of the retained temperature transform identified a substantial long-horizon calibration penalty, but removing calibration did not establish improvement on external instruments. These findings motivate a new development protocol; the already inspected dates and assets are not untouched confirmation.

## Selection before test

`TechnicalTrendProtocol.Selection` enables a separate, configurable chronological selection stage inside the existing pre-test calibration partition. The native classifier and its normalization continue to fit only on the original training partition. All original training/calibration class-support and maturity checks remain blocking.

The calibration decision dates are sorted and split at `ValidationFraction`. Earlier rows can fit the temperature only when their outcome endpoint is **strictly before** the later validation start. All assets at one decision time stay together. The later partition chooses between the raw classifier, the temperature-calibrated classifier and the original past-training-frequency reference. Test rows and external assets are not inputs to this choice.

Both inner partitions must preserve the protocol's `MinimumClassSupport` in every class. Validation must also contain `MinimumValidationDates` distinct decision dates. If either requirement fails, the artifact explicitly serves `Reference` with reason `InsufficientPurgedSelectionSupport`; no threshold or support requirement is silently reduced. This is a conservative operational fallback, not a trained-model success.

Eligible learned variants must improve **both** validation log loss and Brier score over the reference by strictly more than their configurable nonnegative margins. Rank eligible variants by log loss, Brier score, then prefer raw on a tie. If none qualify, serve `Reference`. The fitted temperature is not refitted on the validation outcomes after the choice. The final chosen route, validation losses, support counts and temporal endpoints are retained in the content-bound model.

The reference remains past per-asset training frequencies for known assets and pooled training frequencies for unseen assets. No external outcomes estimate these frequencies. A fallback does not guarantee future superiority: it avoids imposing a learned variant when this pre-test selection cannot support one.

## Configuration

```json
"Selection": {
  "Enabled": true,
  "ValidationFraction": 0.5,
  "MinimumValidationDates": 63,
  "MinimumLogLossImprovement": 0.0,
  "MinimumBrierImprovement": 0.0
}
```

Medium exploratory uses 63 minimum validation dates; long uses 252. These lengths are evidence guards, not claims of independent observations. Retained evidence is likely insufficient for long selection; fallback is expected when it is. The original short profile and original blocked primary profiles retain their previous explicit protocols for comparison. Omit `Selection` or set `Enabled=false` for the legacy research path. Calibration itself remains independently configurable; disabling it leaves raw versus reference selection.

## Audit and inference

Native observation exports retain raw, calibrated and actually served probabilities with `PredictionMode`. If insufficient support prevents fitting an inner temperature, `CalibrationStatus=InsufficientSupportIdentityOnly` explicitly identifies the identity-transform diagnostic; it is not a fitted calibrator. Grouped horizon forecasts expose the same serving mode and reason. Independent Python diagnostics validate that served probabilities match the declared mode, count routes and calibration states, and score both native ablations without replacing the selected strategy after observing test results.

Every configuration includes its probability-selection settings in its identity. Development configuration ranking remains exploratory and is not an acceptance or deployment gate. `ScientificGatePassed=false`, `PredictiveValidation=NotEstablished`, the existing uncertainty requirements and both blocking C# coverage gates remain unchanged. No automatic deployment or trading is enabled.

## Remaining evidence limits

These changes cannot manufacture longer histories, absent bearish test regimes, independent annual observations or predictive information in technical features. More qualified history and genuinely later observations are still needed. Recent-frequency references, a rolling long training window, and additional feature families require separately specified experiments; they are not selected retrospectively using the present external scores.

## Executed verification on the retained corpus

[Pilot 39660814333](https://github.com/dali1919/AlgoTrader/actions/runs/39660814333) executed source `ffe7b15cbd21531f97dc7d085bbffd3a8752b403`. All 26 declared configurations completed their folds. The [downloaded artifact](https://github.com/dali1919/AlgoTrader/actions/runs/39660814333/artifacts/12372699634) ZIP SHA256 is `d8b8a3008a264e8c019cf65e95e134c7961a03abd2541e8037465cf80201a872`; local independent arithmetic reproduced the selected strategy's development/external Brier skills, and the bundle plus all five forecast hashes matched their retained evidence.

| Horizon | Previous served external Brier skill | Guarded external Brier skill | Guarded mode |
|---|---:|---:|---|
| Short | +1.108% | +1.108% | Original calibrated classifier |
| Medium | -2.962% | 0.000% | Reference on all six folds |
| Long | -9.850% | 0.000% | Reference on both folds |

**Zero skill is exact reference fallback, not improved ML skill.** Every medium/long served probability vector equals its past-frequency reference. The chosen underlying configurations are logistic/Core14 because all guarded configurations tie at reference loss. Unserved raw ablations for those selected configurations still have external skills of -5.247% (medium) and -5.600% (long). Calibration diagnostics use `InsufficientSupportIdentityOnly`; no fitted inner calibrator is implied.

The medium fitting class counts after the additional purge are `[77,16,0]`, `[0,46,44]`, `[49,41,0]`, `[0,55,38]`, `[0,56,34]`, and `[48,17,25]`; every window fails the unchanged minimum of 25 per fitting class. Long has zero eligible inner fitting rows after purging 252-session outcomes; its validation windows also have only 125/251 dates against the configured minimum 252. These measured deficits explain fallback. Original outer training/calibration checks still pass for these exploratory recipes; original primary profiles retain their blockers.

Complete simultaneous native forecasts were issued for SPY, QQQ, VGK, EWJ and EWH at the historical observation `2026-10-16T20:00:00Z`, explicitly marking medium/long as `Reference` with reason `InsufficientPurgedSelectionSupport`. They are retrospective research outputs, not live or prospectively registered predictions.

TDD red [CI 39659975664](https://github.com/dali1919/AlgoTrader/actions/runs/39659975664) observed the missing selector/options/variant API. The local three new Python diagnostics tests failed before implementation and passed afterward. Implementation [CI 39660814277](https://github.com/dali1919/AlgoTrader/actions/runs/39660814277) passed all 270 Python cases, 53 native ML NUnit cases, Release/Debug builds, integration/data-certification suites and both unchanged coverage gates: 15,460/16,732 global lines (92.4%), 1,305/1,343 changed lines (97.2%). Its final formatting check found an anonymous-object layout issue, corrected in the following commit; that earlier run is not reported as fully green. The local SDK build remains blocked in this environment's process-information API, so native checks are CI evidence.
