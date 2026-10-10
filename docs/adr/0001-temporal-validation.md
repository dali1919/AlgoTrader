# ADR 0001: Temporal validation and model lineage

- Status: accepted
- Date: 2026-10-10

## Context

The audit recommends a single frozen training cutoff for every walk-forward run. The current implementation supports expanding walk-forward evaluation: each test fold trains only from information available at that fold's cutoff. A global cutoff can skip folds before the date and is useful for a fixed holdout, but is not required for valid expanding walk-forward evaluation.

The pipeline filters market rows by the caller's cutoff, excludes documents first seen or published after that cutoff, rebuilds vocabulary at each training cutoff, excludes training labels whose forecast plus embargo window reaches the training cutoff, and limits test labels to the final evaluation cutoff.

## Decision

Keep optional `FrozenTrainingCutoff` for fixed holdout experiments. When omitted, each fold uses its timestamp as the training cutoff; the pipeline must never train from unrestricted latest data. Preserve embargo and timestamp guards for text features and market labels. Forecast output includes each fold's training cutoff for auditability.

Treat retrospective associations as exploratory. Modern language models and current universe membership can contain historical-knowledge or survivorship bias; point-in-time filtering alone does not prove investable performance.

## Model lineage

The extraction version is derived from model name, prompt contract, token limit, and prompt hash. Cached analyses and signals use this key, so prompt/model changes do not silently reuse previous outputs.
