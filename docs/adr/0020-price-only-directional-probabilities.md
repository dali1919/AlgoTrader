# ADR 0020 — Price-only direction with adaptive stability

Status: implemented research increment; predictive validation not established.

## Financial requirement

Estimate three mutually exclusive probabilities at a five-trading-session horizon: Down, Stable, Up. Input features use historical prices only. Preserve the qualified ten-instrument scope and the original downside-shock experiment. This increment has a separately identified target and protocol; its scores cannot be compared directly with the binary shock scores.

## Stability definition

Let G(t) be the qualified gross-reinvestment level, sigma(t) the population standard deviation of the last 90 daily log returns, and m(t) = log(G(t)/G(t-20)). At the end of session t, freeze:

```
b(t) = max(log(1.005), 0.5 * sigma(t) * sqrt(5) + 0.5 * abs(m(t)) * 5 / 20)
lower(t) = G(t) * exp(-b(t))
upper(t) = G(t) * exp(+b(t))
```

At session t+5, classify log(G(t+5)/G(t)) below -b(t) as Down, above +b(t) as Up, and inclusively between both as Stable. The width depends on current level, recent activity and trend strength; it is symmetric in log space around the current level. Trend never shifts the centre, which would otherwise classify a continuing uptrend as neutral. The 0.5% minimum upper move, volatility coefficient and trend coefficient are initial engineering assumptions fixed before score inspection, not claimed economic optima or transaction-cost estimates. The lower floor is reciprocal (1/1.005), consistent with symmetric log bounds.

The label describes terminal direction, not every movement inside the horizon. A large decline followed by recovery may be Stable here and a positive downside-shock event in the preserved binary experiment. The two targets answer different questions.

## Model and temporal controls

Use seven price-derived features: one-session return, five-session return, 90-session volatility, 90-session drawdown, 20-session log trend, deviation from the trailing 20-session arithmetic mean, and frozen log half-width. Do not use volume, macro, news, text or an external signal. Price adjustment and retained corporate actions follow the existing qualified convention; corporate actions are not extra predictive features.

A deterministic L2-regularized multinomial logistic model uses train-only means/scales and stable softmax probabilities in [Down, Stable, Up] order. Quarterly folds begin in 2020. Each asset's training cutoff excludes five preceding observed sessions; both feature time and the complete outcome-knowledge time must be strictly before that boundary. Require at least 100 training rows and 25 rows of every class. Insufficient folds are explicitly skipped; no evaluable fold is an error. Test labels must mature by the evaluation cutoff. The last five rows per asset remain unlabelled.

Archive a final fitted model and ten latest estimates separately from evaluation models. Their generation time is recorded and they are marked RetrospectiveReconstructionNotProspectivelyRegistered. These estimates refer to the last retained session, not a live feed or prospectively registered outcome. Dataset/source/protocol/model hashes, normalization, coefficients, counts, class-prevalence comparators and prediction probabilities are retained for replay.

## Acceptance and tradeoffs

Evaluate multiclass Brier (sum over three classes, range 0–2), log-loss, accuracy, confusion matrix and per-class reliability bins; repeat by year and asset. Compare Brier with train-only global and per-asset frequency vectors, falling back to global below 50 asset rows. Independent Python/Decimal replay reconstructs the entire financial input, all features/bands/labels, training membership/normalization/baselines and inference probabilities, then recomputes the scores. It does not independently optimize the full fitted coefficient trajectory.

Preserve existing certificates and the original frozen price-only binary comparator. No new dependency, paid provider, scope expansion, automatic promotion or trade execution. All years in this experiment remain retrospective development; confidence in predictive advantage requires a separately frozen confirmation/prospective protocol. Persistence is the existing offline research evidence workflow with fresh output directories; this increment does not introduce a production model registry or HTTP inference service.
