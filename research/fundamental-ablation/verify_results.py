"""Independent augmented least-squares, SciPy rank and bootstrap replay."""
import argparse
import collections
import hashlib
import json
from pathlib import Path

import numpy as np
from scipy.stats import rankdata, spearmanr


def verify(output):
    registration = json.loads((output / 'registration.json').read_text())
    protocol = registration['protocol']
    parent = protocol['inheritedProtocol']
    rows = json.loads((output / 'prepared-rows.json').read_text())
    predictions = json.loads((output / 'predictions.json').read_text())
    summary = json.loads((output / 'summary.json').read_text())
    models = list(protocol['models'])
    maximum_prediction_error = 0.
    for cutoff in parent['fit']['cutoffs']:
        year = cutoff[:4]
        fit = [r for r in rows if parent['fit']['firstDecision'] <= r['date'] < cutoff
               and r['exitSession'] < cutoff]
        test = [r for r in predictions if r['date'][:4] == year]
        counts = collections.Counter(r['date'] for r in fit)
        weights = np.array([1 / counts[r['date']] for r in fit])
        weights /= weights.sum()
        y = np.array([r['target'] for r in fit])
        support = json.loads((output / f'{year}-support.json').read_text())
        partition_hash = hashlib.sha256(json.dumps(
            [(r['symbol'], r['date'], r['target']) for r in fit], separators=(',', ':')).encode()).hexdigest()
        assert partition_hash == support['trainPartitionSha256']
        assert len(fit) == support['rows'] and len(counts) == support['dates']
        stored = json.loads((output / f'{year}-models.json').read_text())['models']
        for name, columns in protocol['models'].items():
            x = np.array([r['features'] for r in fit])[:, columns]
            mean = np.average(x, axis=0, weights=weights)
            scale = np.sqrt(np.average((x - mean) ** 2, axis=0, weights=weights))
            scale[scale == 0] = 1
            z = np.column_stack([np.ones(len(fit)), (x - mean) / scale])
            # Include the intercept in an augmented least-squares problem;
            # penalize slopes only, unlike the implementation's centered normal equations.
            penalty = np.sqrt(parent['fit']['ridgeL2']) * np.eye(z.shape[1])[1:]
            design = np.vstack([z * np.sqrt(weights[:, None]), penalty])
            response = np.concatenate([y * np.sqrt(weights), np.zeros(len(columns))])
            beta = np.linalg.lstsq(design, response, rcond=None)[0]
            xt = np.array([r['features'] for r in test])[:, columns]
            expected = np.column_stack([np.ones(len(test)), (xt - mean) / scale]) @ beta
            actual = np.array([r[name] for r in test])
            error = float(np.max(np.abs(expected - actual)))
            maximum_prediction_error = max(maximum_prediction_error, error)
            np.testing.assert_allclose(actual, expected, atol=1e-12, rtol=0)
            np.testing.assert_allclose(stored[name]['coefficients'], beta[1:], atol=1e-12, rtol=0)
            np.testing.assert_allclose(stored[name]['mean'], mean, atol=1e-12, rtol=0)
    groups = collections.defaultdict(list)
    for row in predictions:
        groups[row['date'][:7]].append(row)
    monthly = {m: [] for m in models}
    folds = {m: collections.defaultdict(list) for m in models}
    for panel in groups.values():
        for name in models:
            value = float(spearmanr([r[name] for r in panel], [r['target'] for r in panel]).statistic)
            monthly[name].append(value)
            folds[name][panel[0]['fold']].append(value)
            assert np.isfinite(value)
    for name in models:
        np.testing.assert_allclose(np.mean(monthly[name]), summary['metrics'][name]['ic'], atol=1e-14)
        for fold, values in folds[name].items():
            np.testing.assert_allclose(np.mean(values), summary['foldIc'][name][fold], atol=1e-14)
    cfg = protocol['uncertainty']
    calendar = [f'{y}-{m:02}' for y in (2024, 2025, 2026) for m in range(1, 13)
                if (y, m) <= (2026, 6)]
    symbols = sorted({r['symbol'] for r in rows})
    assert len(symbols) == 20
    data = {month: (np.array([symbols.index(r['symbol']) for r in panel]),
                    np.array([[r['target'] for r in panel]] + [[r[m] for r in panel] for m in models]))
            for month, panel in groups.items()}
    rng = np.random.default_rng(cfg['seed'])
    accepted = []
    attempts = 0
    rejected = 0
    claims = protocol['primaryClaims']
    while len(accepted) < cfg['replicates'] and attempts < cfg['maximumAttempts']:
        attempts += 1
        starts = rng.integers(30, size=10)
        draw = np.concatenate([(start + np.arange(3)) % 30 for start in starts])
        weights = np.bincount(rng.integers(20, size=20), minlength=20)
        gains = []
        invalid = False
        for index, count in sorted(collections.Counter(draw).items()):
            month = calendar[index]
            if month not in data:
                continue
            ids, values = data[month]
            expanded = np.repeat(values, weights[ids], axis=1)
            if expanded.shape[1] < 2:
                invalid = True
                break
            ranked = rankdata(expanded, axis=1)
            ranked -= ranked.mean(axis=1)[:, None]
            norms = np.linalg.norm(ranked, axis=1)
            if (norms == 0).any():
                invalid = True
                break
            ic = ranked[1:] @ ranked[0] / (norms[1:] * norms[0])
            lookup = dict(zip(models, ic))
            gains.extend([[lookup[a] - lookup[b] for a, b in claims]] * count)
        if invalid or not gains:
            rejected += 1
            continue
        accepted.append(np.mean(gains, axis=0))
    assert len(accepted) == cfg['replicates']
    alpha = (1 - cfg['twoSidedIntervalLevel']) / 2
    intervals = np.quantile(accepted, [alpha, 1 - alpha], axis=0).T
    actual = np.array([c['interval'] for c in summary['claims']])
    np.testing.assert_allclose(intervals, actual, atol=1e-12, rtol=0)
    assert rejected == summary['bootstrap']['rejected']
    for claim in summary['claims']:
        a, b = claim['model'], claim['reference']
        positives = sum(np.mean(folds[a][f]) > np.mean(folds[b][f]) for f in folds[a])
        assert positives == claim['positiveFolds']
    proof = {'status': 'Passed', 'annualPartitions': 3, 'independentLeastSquaresFits': 9,
             'predictionChecks': len(predictions) * 3, 'monthlyIcChecks': len(groups) * 3,
             'maximumPredictionError': maximum_prediction_error,
             'bootstrapDraws': len(accepted), 'rejected': rejected,
             'maximumIntervalError': float(np.max(np.abs(intervals - actual)))}
    return proof


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    print(json.dumps(verify(args.output), indent=2))
