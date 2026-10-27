"""Matched-panel exploratory attribution; no tuning, portfolio or serving change."""
import argparse
import collections
import hashlib
import importlib.util
import json
from pathlib import Path

import numpy as np

COMMON_PATH = Path(__file__).with_name('compare-relative-selection.py')
spec = importlib.util.spec_from_file_location('relative_selection_common', COMMON_PATH)
common = importlib.util.module_from_spec(spec)
spec.loader.exec_module(common)

FEATURE_GROUPS = {
    'RidgeTechnical': (4, 5, 6, 7),
    'RidgeFundamental': (0, 1, 2, 3),
    'RidgeCombined': tuple(range(8)),
}
MODELS = tuple(FEATURE_GROUPS)
CLAIMS = (('RidgeCombined', 'RidgeTechnical'), ('RidgeCombined', 'RidgeFundamental'))


def fit_variants(x, y, weights, penalty):
    return {name: common.fit_ridge(x[:, columns], y, weights, penalty)
            for name, columns in FEATURE_GROUPS.items()}


def predict_variants(models, x):
    return {name: common.ridge_predict(models[name], x[:, columns])
            for name, columns in FEATURE_GROUPS.items()}


def month_calendar(start, end):
    year, month = map(int, start.split('-'))
    result = []
    while f'{year:04}-{month:02}' <= end:
        result.append(f'{year:04}-{month:02}')
        month += 1
        if month == 13:
            year += 1
            month = 1
    return result


def passes_gate(claims, fold_count, rejection_fraction, config, maximum_rejection):
    return (len(claims) == 2 and fold_count == config['requiredHalfYears']
            and rejection_fraction <= maximum_rejection
            and all(c['interval'][0] > config['minimumLowerBoundExclusive']
                    and c['positiveFolds'] >= config['positiveHalfYears'] for c in claims))


def monthly_metrics(rows):
    groups = collections.defaultdict(list)
    for row in rows:
        groups[row['date']].append(row)
    output = []
    for day, panel in sorted(groups.items()):
        target = np.array([r['target'] for r in panel])
        for name in MODELS:
            scores = np.array([r[name] for r in panel])
            ic = common.spearman(scores, target)
            if ic is None:
                raise ValueError(f'Undefined original IC: {day} {name}; no date dropping')
            output.append({'date': day, 'fold': panel[0]['fold'], 'model': name,
                           'names': len(panel), 'ic': ic,
                           'mse': float(np.mean((scores - target) ** 2)),
                           'zeroForecastMse': float(np.mean(target ** 2))})
    return output


def bootstrap(rows, protocol, symbols):
    cfg = protocol['uncertainty']
    calendar = month_calendar(cfg['calendarStart'], cfg['calendarEndInclusive'])
    groups = collections.defaultdict(list)
    for row in rows:
        groups[row['date'][:7]].append(row)
    prepared = {}
    for month, panel in sorted(groups.items()):
        prepared[month] = (np.array([symbols.index(r['symbol']) for r in panel]),
                           np.array([r['target'] for r in panel]),
                           {m: np.array([r[m] for r in panel]) for m in MODELS})
    rng = np.random.default_rng(cfg['seed'])
    accepted = []
    attempts = 0
    rejected = 0
    while len(accepted) < cfg['replicates'] and attempts < cfg['maximumAttempts']:
        attempts += 1
        draw = common.block_indices(rng, len(calendar), cfg['calendarBlockMonths'])
        weights = np.bincount(rng.integers(len(symbols), size=len(symbols)), minlength=len(symbols))
        counts = collections.Counter(calendar[i] for i in draw)
        values = []
        invalid = False
        # Stable month order avoids hash-dependent summation of identical draws.
        for month, count in sorted(counts.items()):
            if month not in prepared:
                continue
            index, target, scores = prepared[month]
            correlations = {m: common.spearman(scores[m], target, weights[index]) for m in MODELS}
            if any(v is None for v in correlations.values()):
                invalid = True
                break
            values.extend([[correlations[a] - correlations[b] for a, b in CLAIMS]] * count)
        if invalid or not values:
            rejected += 1
            continue
        accepted.append(np.mean(values, axis=0))
        if len(accepted) % 1000 == 0:
            print('Bootstrap replicates', len(accepted), flush=True)
    if len(accepted) != cfg['replicates']:
        raise ValueError('Insufficient identifiable bootstrap draws')
    alpha = (1 - cfg['twoSidedIntervalLevel']) / 2
    intervals = np.quantile(accepted, [alpha, 1 - alpha], axis=0).T
    return intervals, {'accepted': len(accepted), 'rejected': rejected, 'attempts': attempts,
                       'rejectionFraction': rejected / attempts}


def validate_protocol(protocol):
    declared = {name: tuple(columns) for name, columns in protocol['models'].items()}
    if declared != FEATURE_GROUPS or tuple(map(tuple, protocol['primaryClaims'])) != CLAIMS:
        raise ValueError('Unsupported registered feature groups or claims')
    if common.sha(COMMON_PATH) != protocol['parentScriptSha256']:
        raise ValueError('Parent implementation hash mismatch')
    if not protocol['noTuning'] or protocol['gate']['promotionAllowed']:
        raise ValueError('Exploratory protocol cannot tune or promote')


def run(qualified, qualification_policy, prices, events, protocol_path, output):
    import scipy
    import lightgbm

    protocol = json.loads(protocol_path.read_text())
    validate_protocol(protocol)
    parent = protocol['inheritedProtocol']
    # Bind the exact inherited file as well as its embedded representation.
    parent_path = Path(__file__).resolve().parents[1] / 'research/relative-selection/protocol.v1.json'
    if common.sha(parent_path) != protocol['parentProtocolSha256'] or json.loads(parent_path.read_text()) != parent:
        raise ValueError('Parent protocol mismatch')
    versions = {'numpy': np.__version__, 'scipy': scipy.__version__, 'lightgbm': lightgbm.__version__}
    if versions != parent['versions']:
        raise ValueError('Runtime differs from registered dependencies')
    inputs = {'qualifiedRows': qualified, 'qualificationPolicy': qualification_policy,
              'prices': prices, 'eventsManifest': events / 'events-manifest.json'}
    for name, path in inputs.items():
        if common.sha(path) != parent['inputHashes'][name]:
            raise ValueError('Input hash mismatch: ' + name)
    output.mkdir(parents=True, exist_ok=False)
    common.write_json(output / 'registration.json', {
        'protocol': protocol, 'protocolSha256': common.sha(protocol_path),
        'scriptSha256': common.sha(Path(__file__)), 'versions': versions})
    rows, admission, symbols = common.prepare_rows(qualified, prices, events, parent)
    common.write_json(output / 'prepared-rows.json', rows)
    common.write_csv(output / 'date-admission.csv', admission)
    evaluated = []
    supports = []
    for cutoff in parent['fit']['cutoffs']:
        year = cutoff[:4]
        training = common.mature_rows([r for r in rows if r['date'] >= parent['fit']['firstDecision']], cutoff)
        if len({r['date'] for r in training}) < parent['fit']['minimumDateCount']:
            raise ValueError('Insufficient registered training support')
        test = [r for r in rows if r['date'][:4] == year
                and parent['evaluation']['start'] <= r['date'] < parent['evaluation']['endExclusive']]
        if not test:
            raise ValueError('Missing registered evaluation year')
        x = np.array([r['features'] for r in training])
        y = np.array([r['target'] for r in training])
        weights = common.date_weights(training)
        models = fit_variants(x, y, weights, parent['fit']['ridgeL2'])
        names = {m: [parent['features'][i] for i in columns] for m, columns in FEATURE_GROUPS.items()}
        common.write_json(output / f'{year}-models.json', {'models': models, 'featureNames': names})
        support = {'year': year, 'cutoff': cutoff, 'rows': len(training),
                   'dates': len({r['date'] for r in training}),
                   'lastLabelMaturity': max(r['exitSession'] for r in training),
                   'trainPartitionSha256': hashlib.sha256(json.dumps(
                       [(r['symbol'], r['date'], r['target']) for r in training],
                       separators=(',', ':')).encode()).hexdigest(),
                   'testDates': len({r['date'] for r in test})}
        common.write_json(output / f'{year}-support.json', support)
        supports.append(support)
        predictions = predict_variants(models, np.array([r['features'] for r in test]))
        evaluated.extend({**row, 'fold': year + ('H1' if row['date'][5:7] < '07' else 'H2'),
                          **{m: float(predictions[m][i]) for m in MODELS}} for i, row in enumerate(test))
        print('Completed matched annual fits', year, support, flush=True)
    common.write_json(output / 'predictions.json', evaluated)
    metrics = monthly_metrics(evaluated)
    common.write_csv(output / 'monthly-metrics.csv', metrics)
    aggregate = {m: {key: float(np.mean([r[key] for r in metrics if r['model'] == m]))
                     for key in ('ic', 'mse', 'zeroForecastMse')} for m in MODELS}
    folds = {m: {f: float(np.mean([r['ic'] for r in metrics if r['model'] == m and r['fold'] == f]))
                 for f in sorted({r['fold'] for r in metrics})} for m in MODELS}
    intervals, draws = bootstrap(evaluated, protocol, symbols)
    claims = [{'model': a, 'reference': b, 'meanIcGain': aggregate[a]['ic'] - aggregate[b]['ic'],
               'interval': interval.tolist(),
               'positiveFolds': sum(folds[a][f] > folds[b][f] for f in folds[a])}
              for (a, b), interval in zip(CLAIMS, intervals)]
    gate = passes_gate(claims, len(next(iter(folds.values()))), draws['rejectionFraction'],
                       protocol['gate'], protocol['uncertainty']['maximumRejectionFraction'])
    summary = {'scope': protocol['scope'], 'rows': len(evaluated),
               'dates': len({r['date'] for r in evaluated}), 'issuerCount': len({r['symbol'] for r in evaluated}),
               'fits': supports, 'metrics': aggregate, 'foldIc': folds, 'claims': claims,
               'bootstrap': draws, 'passesExploratoryIncrementGate': gate,
               'noPromotion': True, 'noStrategyPnl': True, 'freshConfirmation': False}
    common.write_json(output / 'summary.json', summary)
    print(json.dumps(summary, indent=2))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('qualified', 'qualification_policy', 'prices', 'events', 'protocol', 'output'):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    run(args.qualified, args.qualification_policy, args.prices, args.events, args.protocol, args.output)
