"""Paired descriptive analysis; date blocks retain cross-asset/seed dependence."""
import argparse
import base64
from collections import defaultdict
import json
import math
from pathlib import Path
import numpy as np


def scores(probabilities, label):
    p = np.asarray(probabilities, dtype=float)
    if p.ndim != 1 or len(p) < 2 or not np.isfinite(p).all() or (p < 0).any() or abs(p.sum() - 1) > 1e-6:
        raise ValueError('Invalid probability distribution')
    return (-math.log(max(1e-15, p[label])), float(((p - np.eye(len(p))[label]) ** 2).sum()),
            float(int(p.argmax()) == label))


def paired_interval(values, block, segments=None):
    values = np.asarray(values, dtype=float)
    result = {'mean': float(values.mean()), 'dates': len(values), 'block': block,
              'effective_blocks': len(values) // block, 'low': None, 'high': None}
    segments = [values] if segments is None else [np.asarray(segment) for segment in segments]
    if result['effective_blocks'] < 8 or any(len(segment) < 4 * block for segment in segments):
        return result
    rng = np.random.default_rng(781)
    sums = np.zeros(2000)
    for segment in segments:
        starts = rng.integers(0, len(segment), size=(2000, math.ceil(len(segment) / block), 1))
        indices = (starts + np.arange(block)) % len(segment)
        samples = segment[indices].reshape(2000, -1)[:, :len(segment)]
        sums += samples.sum(axis=1)
    bootstraps = sums / len(values)
    result['low'], result['high'] = map(float, np.quantile(bootstraps, [.025, .975]))
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('root', type=Path)
    args = parser.parse_args()
    groups, observations, diagnostics = defaultdict(list), {}, []
    detailed = defaultdict(list)
    if len(list(args.root.glob('*/report.json'))) != 27:
        raise ValueError('All 27 campaigns must finish before analysis')
    variants = {'raw': 'RawProbabilities', 'calibrated': 'CalibratedProbabilities',
                'selected': 'Probabilities', 'reference': 'ReferenceProbabilities'}
    for path in sorted(args.root.glob('*/observations.jsonl')):
        horizon, mode, seed = path.parent.name.split('-')
        for line in path.read_text().splitlines():
            row = json.loads(line)
            for variant, field in variants.items():
                metric = scores(row[field], row['Class'])
                key = (horizon, row['Cohort'], variant, mode)
                groups[key].append(metric)
                observations[(horizon, row['Cohort'], variant, mode, seed, row['Symbol'], row['AsOf'])] = (metric, row['Fold'])
                if variant == 'raw':
                    for axis, value in [('fold', row['Fold']), ('class', str(row['Class']))]:
                        detailed[key + (axis, value)].append(metric)
        for artifact in path.parent.glob('*.model.json'):
            model = json.loads(artifact.read_text())
            payload = json.loads(base64.b64decode(model['Pipeline']))
            trace = payload['Trace']
            active = [item for item in trace if not item['Warmup']]
            diagnostics.append({'horizon': horizon, 'mode': mode, 'seed': seed,
                'model': artifact.name, 'train_rows': model['TrainingRows'], 'selection': model['Selection']['Mode'],
                'final_ce': trace[-1]['CrossEntropy'], 'first_ce': trace[0]['CrossEntropy'],
                'mean_drift': np.mean([item['ProbabilityDrift'] for item in active]),
                'budget_violation_fraction': np.mean([item['ProbabilityDrift'] > .0001 for item in active]),
                'final_penalty': trace[-1]['NextPenalty'], 'backtracks': sum(item['Backtracks'] for item in trace),
                'rejections': sum(item['RejectedSteps'] for item in trace)})
    summary = []
    for key, metrics in sorted(groups.items()):
        summary.append(dict(zip(['horizon', 'cohort', 'variant', 'mode'], key), n_predictions=len(metrics),
                            **dict(zip(['logloss', 'brier', 'accuracy'], np.mean(metrics, axis=0)))))
    comparisons = []
    for horizon, sessions in [('Short', 5), ('Medium', 63), ('Long', 252)]:
        for cohort in ['Development', 'ExternalAsset']:
            for variant in variants:
                for mode in ['Fixed', 'AdaptivePi']:
                    dates = defaultdict(list)
                    for key, (metric, fold) in observations.items():
                        if key[:4] != (horizon, cohort, variant, mode):
                            continue
                        reference_key = key[:3] + ('Baseline',) + key[4:]
                        baseline, baseline_fold = observations[reference_key]
                        assert fold == baseline_fold
                        dates[(fold, key[-1])].append(np.asarray(metric[:2]) - baseline[:2])
                    if not dates:
                        raise ValueError('Missing paired observations')
                    date_metrics = [(fold, np.mean(values, axis=0)) for (fold, date), values in sorted(dates.items())]
                    for column, metric_name in enumerate(['logloss', 'brier']):
                        segments = defaultdict(list)
                        for fold, values in date_metrics:
                            segments[fold].append(values[column])
                        for block in [sessions, 2 * sessions]:
                            estimate = paired_interval([item[1][column] for item in date_metrics], block, list(segments.values()))
                            comparisons.append(dict(horizon=horizon, cohort=cohort, variant=variant, mode=mode,
                                                    metric=metric_name, **estimate))
    # Descriptive seed/fold/class/asset breakdowns: no claims based on repeated seeds as independent data.
    breakdown = []
    for key, values in detailed.items():
        breakdown.append(dict(zip(['horizon', 'cohort', 'variant', 'mode', 'axis', 'value'], key),
                              n_predictions=len(values), logloss=float(np.mean(values, axis=0)[0]),
                              brier=float(np.mean(values, axis=0)[1])))
    for axis, index in [('seed', 4), ('asset', 5)]:
        buckets = defaultdict(list)
        for key, (metric, fold) in observations.items():
            if key[2] == 'raw':
                buckets[key[:4] + (key[index],)].append(metric)
        for key, values in buckets.items():
            breakdown.append(dict(zip(['horizon', 'cohort', 'variant', 'mode', 'value'], key), axis=axis,
                                  logloss=float(np.mean(values, axis=0)[0]), brier=float(np.mean(values, axis=0)[1])))
    result = {'summary': summary, 'paired_differences': comparisons, 'diagnostics': diagnostics, 'breakdown': breakdown,
              'interval_note': 'Exploratory circular-date-block percentile intervals within folds; seeds and assets averaged per date; no multiplicity adjustment. Null if fewer than eight total blocks or fewer than four blocks in any fold. Circular resampling assumes local stationarity within each fold.'}
    (args.root / 'analysis.json').write_text(json.dumps(result, indent=2))
    for row in summary:
        if row['variant'] in ('raw', 'selected'):
            print(row)


if __name__ == '__main__':
    main()
