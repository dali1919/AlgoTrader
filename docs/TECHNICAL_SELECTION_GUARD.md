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
