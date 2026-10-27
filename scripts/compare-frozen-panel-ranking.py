"""One registered three-model experiment on the exact frozen historical subset.

Research proxies, not production experts or a strategy. No tuning or promotion.
"""
import argparse
import collections
import csv
import datetime as dt
import hashlib
import json
import math
from pathlib import Path

import numpy as np

MODELS = ('Momentum', 'RidgeTechnical', 'RidgeCombined')
CLAIMS = (('RidgeTechnical', 'Momentum'), ('RidgeCombined', 'RidgeTechnical'))
FUNDAMENTAL = ['RevenueYoY', 'NetMargin', 'CfoToAssets', 'Accruals']
TECHNICAL = ['cashReturn20', 'cashReturn60', 'cashLogVolatility20', 'cashMomentum252to21']
GROUPS = {'RidgeTechnical': list(range(4, 8)), 'RidgeCombined': list(range(8))}


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def validate_models(models):
    expected = {'Momentum': TECHNICAL[-1:], 'RidgeTechnical': TECHNICAL,
                'RidgeCombined': FUNDAMENTAL + TECHNICAL}
    if models != expected:
        raise ValueError('Registered model/feature groups changed')


def mature_rows(rows, cutoff):
    return [r for r in rows if r['date'] < cutoff and r['maturityDate'] < cutoff]


def date_weights(rows):
    counts = collections.Counter(r['date'] for r in rows)
    return np.array([1. / counts[r['date']] for r in rows])


def fit_ridge(x, y, weights, penalty):
    x, y, weights = np.asarray(x, float), np.asarray(y, float), np.asarray(weights, float)
    if not np.all(np.isfinite(x)) or not np.all(np.isfinite(y)) or np.any(weights <= 0) or penalty <= 0:
        raise ValueError('Finite training data, positive weights and penalty required')
    weights = weights / weights.sum()
    mean = weights @ x
    scale = np.sqrt(weights @ ((x - mean) ** 2))
    scale[scale == 0] = 1
    z = (x - mean) / scale
    intercept = float(weights @ y)
    coefficients = np.linalg.solve(z.T @ (weights[:, None] * z) + penalty * np.eye(x.shape[1]),
                                   z.T @ (weights * (y - intercept)))
    return {'mean': mean.tolist(), 'scale': scale.tolist(), 'intercept': intercept,
            'coefficients': coefficients.tolist()}


def predict_ridge(model, x):
    return model['intercept'] + ((np.asarray(x) - np.array(model['mean'])) / np.array(model['scale'])) @ np.array(model['coefficients'])


def fit_models(x, y, weights, penalty):
    return {name: fit_ridge(x[:, columns], y, weights, penalty) for name, columns in GROUPS.items()}


def cash_log_index(closes, dividends):
    close, cash = np.asarray(closes, float), np.asarray(dividends, float)
    if close.shape != cash.shape or np.any(close <= 0) or np.any(cash < 0) or not np.all(np.isfinite(close + cash)):
        raise ValueError('Aligned finite cash/close arrays required')
    return np.concatenate(([0.], np.cumsum(np.log((close[1:] + cash[1:]) / close[:-1]))))


def technical_from_index(index, i):
    if i < 252 or i >= len(index):
        raise ValueError('A complete 252-session trailing feature window is required')
    return [math.expm1(index[i] - index[i - 20]), math.expm1(index[i] - index[i - 60]),
            float(np.std(np.diff(index[i - 20:i + 1]), ddof=1)),
            math.expm1(index[i - 21] - index[i - 252])]


def technical_features(closes, dividends, i):
    return technical_from_index(cash_log_index(closes, dividends), i)


def rank_order(values):
    values = np.asarray(values)
    order = np.argsort(values, kind='stable')
    starts = np.concatenate(([0], np.flatnonzero(np.diff(values[order]) != 0) + 1))
    sizes = np.diff(np.concatenate((starts, [len(values)])))
    return order, starts, sizes


def ranks_from_order(prepared, weights):
    order, starts, sizes = prepared
    counts = np.add.reduceat(np.asarray(weights, float)[order], starts)
    ends = np.cumsum(counts)
    midranks = ends - (counts + 1) / 2
    result = np.empty(len(order), float)
    result[order] = np.repeat(midranks, sizes)
    return result


def weighted_ranks(values, weights):
    weights = np.asarray(weights)
    if np.any(weights < 0) or np.any(weights != np.floor(weights)):
        raise ValueError('Nonnegative integer cluster multiplicities required')
    return ranks_from_order(rank_order(values), weights)


def correlation_ranks(a, b, weights):
    total = weights.sum()
    if total < 2:
        return None
    a = a - weights @ a / total
    b = b - weights @ b / total
    denominator = math.sqrt(float(weights @ (a * a)) * float(weights @ (b * b)))
    return float(weights @ (a * b) / denominator) if denominator > 0 else None


def spearman(x, y, weights=None):
    weights = np.ones(len(x), int) if weights is None else np.asarray(weights)
    return correlation_ranks(weighted_ranks(x, weights), weighted_ranks(y, weights), weights)


def block_indices(rng, n, block):
    starts = rng.integers(n, size=math.ceil(n / block))
    return np.array([(int(start) + k) % n for start in starts for k in range(block)][:n])


def claim_passes(intervals, positive_folds, fold_count, config):
    return (set(intervals) == {'3', '6'} and fold_count == config['requiredHalfYears']
            and positive_folds >= config['positiveHalfYears']
            and all(bounds[0] > config['minimumLowerIcGainExclusive']
                    and bounds[1] - bounds[0] <= config['maximumIntervalWidth']
                    for bounds in intervals.values()))


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, allow_nan=False) + '\n')


def write_csv(path, rows):
    if not rows:
        raise ValueError('A study table cannot be empty')
    with path.open('w', newline='') as stream:
        writer = csv.DictWriter(stream, fieldnames=list(rows[0]), lineterminator='\n')
        writer.writeheader()
        writer.writerows(rows)


def validate_panel_targets(rows):
    groups = collections.defaultdict(list)
    for row in rows:
        groups[row['date']].append(row)
    for panel in groups.values():
        benchmark = math.fsum(r['grossCashReturn'] for r in panel) / len(panel)
        if any(abs(r['target'] - (r['grossCashReturn'] - benchmark)) > 1e-12 for r in panel):
            raise ValueError('Relative label disagrees with exact frozen membership')


def calendar_months(start, end):
    year, month = map(int, start.split('-'))
    result = []
    while f'{year:04}-{month:02}' <= end:
        result.append(f'{year:04}-{month:02}')
        month += 1
        if month == 13:
            year += 1
            month = 1
    return result


def bootstrap(rows, cfg, symbols, block):
    calendar = calendar_months(cfg['calendarStart'], cfg['calendarEndInclusive'])
    grouped = collections.defaultdict(list)
    for row in rows:
        grouped[row['date'][:7]].append(row)
    if set(grouped) != set(calendar):
        raise ValueError('Registered evaluation calendar is incomplete')
    prepared = []
    for month in calendar:
        panel = grouped[month]
        prepared.append((np.array([symbols.index(r['symbol']) for r in panel]),
                         rank_order([r['target'] for r in panel]),
                         {m: rank_order([r[m] for r in panel]) for m in MODELS}))
    rng = np.random.default_rng(cfg['seed'])
    accepted, attempts, rejected = [], 0, 0
    while len(accepted) < cfg['replicates'] and attempts < cfg['maximumAttempts']:
        attempts += 1
        counts = np.bincount(block_indices(rng, len(calendar), block), minlength=len(calendar))
        issuer_weights = np.bincount(rng.integers(len(symbols), size=len(symbols)), minlength=len(symbols))
        deltas, invalid = [], False
        for i in np.flatnonzero(counts):
            indices, target_order, score_orders = prepared[i]
            weights = issuer_weights[indices]
            target = ranks_from_order(target_order, weights)
            correlations = {m: correlation_ranks(ranks_from_order(score_orders[m], weights), target, weights)
                            for m in MODELS}
            if any(v is None for v in correlations.values()):
                invalid = True
                break
            deltas.append(counts[i] * np.array([correlations[a] - correlations[b] for a, b in CLAIMS]))
        if invalid:
            rejected += 1
            continue
        accepted.append(np.sum(deltas, axis=0) / len(calendar))
        if len(accepted) % 1000 == 0:
            print(f'Bootstrap {block} months: {len(accepted)} accepted', flush=True)
    if len(accepted) != cfg['replicates']:
        raise ValueError('Insufficient identifiable bootstrap draws; no inference')
    alpha = (1 - cfg['twoSidedIntervalLevel']) / 2
    draws = np.asarray(accepted)
    intervals = np.quantile(draws, [alpha, 1 - alpha], axis=0, method='linear').T
    return intervals, {'accepted': len(accepted), 'rejected': rejected, 'attempts': attempts,
                       'rejectionFraction': rejected / attempts, 'blockMonths': block}, draws


def prepare_rows(protocol, qualified, receipt_path, inputs):
    paths = {'qualifiedRows': qualified, 'qualificationReceipt': receipt_path, 'rawManifest': inputs / 'manifest.json'}
    for name, path in paths.items():
        if sha(path) != protocol['inputHashes'][name]:
            raise ValueError('Registered input hash mismatch: ' + name)
    receipt = json.loads(receipt_path.read_text())
    if receipt['outputHashes']['qualified-history.csv'] != sha(qualified):
        raise ValueError('Frozen history does not match its qualification receipt')
    with qualified.open() as stream:
        frozen = list(csv.DictReader(stream))
    keys = [(r['symbol'], r['date']) for r in frozen]
    symbols = sorted({r['symbol'] for r in frozen})
    if (len(keys) != len(set(keys)) or len(frozen) != protocol['panel']['rows']
            or len({r['date'] for r in frozen}) != protocol['panel']['monthlyDates']
            or len(symbols) != protocol['panel']['issuerCount']):
        raise ValueError('Frozen panel counts/identities changed')
    manifest_rows = json.loads((inputs / 'manifest.json').read_text())
    manifest = {r['path']: r for r in manifest_rows}
    expected = {'company_tickers.json'} | {s + '/' + k + '.json' for s in symbols for k in ('companyfacts', 'chart')}
    if len(manifest_rows) != len(manifest) or set(manifest) != expected:
        raise ValueError('Incomplete or duplicate retained capture manifest')
    for path, capture in manifest.items():
        if sha(inputs / path) != capture['sha256']:
            raise ValueError('Retained capture changed: ' + path)
    series = {}
    for symbol in symbols:
        document = json.loads((inputs / symbol / 'chart.json').read_text())['chart']['result'][0]
        if document['meta']['symbol'] != symbol or document['meta']['currency'] != 'USD':
            raise ValueError('Retained market identity/currency mismatch')
        dates = [dt.datetime.fromtimestamp(t, dt.timezone.utc).date().isoformat() for t in document['timestamp']]
        if dates != sorted(set(dates)):
            raise ValueError('Unordered/duplicate market sessions')
        lookup = {date: i for i, date in enumerate(dates)}
        dividends = np.zeros(len(dates))
        for event in document.get('events', {}).get('dividends', {}).values():
            date = dt.datetime.fromtimestamp(event['date'], dt.timezone.utc).date().isoformat()
            dividends[lookup[date]] += event['amount']
        actions = set()
        for category in ('splits', 'capitalGains'):
            for event in document.get('events', {}).get(category, {}).values():
                date = dt.datetime.fromtimestamp(event['date'], dt.timezone.utc).date().isoformat()
                actions.add(lookup[date])
        close = document['indicators']['quote'][0]['close']
        series[symbol] = dates, lookup, cash_log_index(close, dividends), actions
    rows = []
    for frozen_row in sorted(frozen, key=lambda r: (r['date'], r['symbol'])):
        symbol, date = frozen_row['symbol'], frozen_row['date']
        for flag in ('nativeComplete', 'referenceMatched', 'priceWindow', 'decisionEligible'):
            if frozen_row[flag] != 'True':
                raise ValueError('Unqualified row in frozen history')
        if frozen_row['futureReview'] != 'False' or frozen_row['pastReview'] != 'False':
            raise ValueError('Action review row in frozen history')
        dates, lookup, index, actions = series[symbol]
        i = lookup[date]
        if i < 252 or i + 63 >= len(dates) or dates[i + 63] != frozen_row['maturityDate']:
            raise ValueError('Frozen label maturity or feature window differs from retained calendar')
        if any(i - 252 <= event <= i + 63 for event in actions):
            raise ValueError('An unqualified action entered the frozen window')
        fundamental = [float(frozen_row[n]) for n in FUNDAMENTAL]
        features = fundamental + technical_from_index(index, i)
        if not np.all(np.isfinite(features)):
            raise ValueError('Nonfinite frozen feature')
        rows.append({'symbol': symbol, 'date': date, 'sector': frozen_row['sector'],
                     'maturityDate': frozen_row['maturityDate'], 'entryDate': dates[i + 1],
                     'target': float(frozen_row['relativeCashReturn']),
                     'grossCashReturn': float(frozen_row['grossCashReturn']), 'features': features,
                     'technicalStartSession': dates[i - 252], 'technicalEndSession': date,
                     'nativeSnapshotId': frozen_row['nativeSnapshotId']})
    validate_panel_targets(rows)
    return rows, symbols


def monthly_metrics(rows):
    grouped = collections.defaultdict(list)
    for row in rows:
        grouped[row['date']].append(row)
    metrics = []
    for date, panel in sorted(grouped.items()):
        target = np.array([r['target'] for r in panel])
        gross = np.array([r['grossCashReturn'] for r in panel])
        q = math.ceil(len(panel) / 4)
        for model in MODELS:
            scores = np.array([r[model] for r in panel])
            ic = spearman(scores, target)
            if ic is None:
                raise ValueError('Undefined original IC; inference stopped without dropping dates')
            order = sorted(range(len(panel)), key=lambda i: (scores[i], panel[i]['symbol']))
            top, bottom = order[-q:], order[:q]
            metrics.append({'date': date, 'fold': panel[0]['fold'], 'model': model, 'names': len(panel),
                            'ic': ic, 'mse': float(np.mean((scores - target) ** 2)) if model != 'Momentum' else None,
                            'zeroForecastMse': float(np.mean(target ** 2)),
                            'grossForwardTopBottomSpread': float(gross[top].mean() - gross[bottom].mean()),
                            'topSymbols': '|'.join(panel[i]['symbol'] for i in top)})
    return metrics


def run(protocol_path, qualified, receipt, inputs, output):
    protocol = json.loads(protocol_path.read_text())
    validate_models(protocol['models'])
    if (protocol['versions'] != {'numpy': np.__version__} or protocol['fundamentalFeatures'] != FUNDAMENTAL
            or protocol['technicalFeatures'] != TECHNICAL or tuple(map(tuple, protocol['primaryClaims'])) != CLAIMS
            or not protocol['noTuning'] or protocol['gate']['promotionAllowed']):
        raise ValueError('Registered runtime, features or scientific settings changed')
    rows, symbols = prepare_rows(protocol, qualified, receipt, inputs)
    test_rows = [r for r in rows if protocol['evaluation']['start'] <= r['date'] < protocol['evaluation']['endExclusive']]
    calendar = calendar_months(protocol['uncertainty']['calendarStart'], protocol['uncertainty']['calendarEndInclusive'])
    if len({r['date'] for r in test_rows}) != protocol['evaluation']['requiredMonthlyDates'] or {r['date'][:7] for r in test_rows} != set(calendar):
        raise ValueError('Exact registered evaluation calendar is incomplete')
    output.mkdir(parents=True, exist_ok=False)
    write_json(output / 'registration.json', {'protocol': protocol, 'protocolSha256': sha(protocol_path),
                                             'scriptSha256': sha(Path(__file__)), 'numpy': np.__version__})
    write_json(output / 'prepared-rows.json', rows)
    predictions, supports = [], []
    for cutoff in protocol['fit']['cutoffs']:
        year = cutoff[:4]
        training = mature_rows([r for r in rows if r['date'] >= protocol['fit']['firstDecision']], cutoff)
        test = [r for r in test_rows if r['date'][:4] == year]
        dates = len({r['date'] for r in training})
        if dates < protocol['fit']['minimumTrainingDates'] or not test:
            raise ValueError('Insufficient registered fit/evaluation support')
        x = np.array([r['features'] for r in training])
        y = np.array([r['target'] for r in training])
        weights = date_weights(training)
        models = fit_models(x, y, weights, protocol['fit']['ridgeL2'])
        write_json(output / (year + '-models.json'), {'featureNames': FUNDAMENTAL + TECHNICAL, 'models': models})
        support = {'cutoff': cutoff, 'rows': len(training), 'dates': dates,
                   'firstDecision': min(r['date'] for r in training), 'lastDecision': max(r['date'] for r in training),
                   'lastLabelMaturity': max(r['maturityDate'] for r in training),
                   'trainPartitionSha256': hashlib.sha256(json.dumps(
                       [(r['symbol'], r['date'], r['maturityDate'], r['target']) for r in training], separators=(',', ':')).encode()).hexdigest(),
                   'testDates': len({r['date'] for r in test}), 'testRows': len(test)}
        supports.append(support)
        write_json(output / (year + '-support.json'), support)
        xt = np.array([r['features'] for r in test])
        fitted = {m: predict_ridge(models[m], xt[:, columns]) for m, columns in GROUPS.items()}
        for i, row in enumerate(test):
            predictions.append({**row, 'fold': year + ('H1' if row['date'][5:7] < '07' else 'H2'),
                                'Momentum': row['features'][7], **{m: float(fitted[m][i]) for m in GROUPS}})
        print('Completed annual fit', year, support, flush=True)
    write_json(output / 'predictions.json', predictions)
    write_csv(output / 'predictions.csv', [{k: v for k, v in row.items() if k != 'features'} for row in predictions])
    metrics = monthly_metrics(predictions)
    write_csv(output / 'monthly-metrics.csv', metrics)
    aggregate = {m: {k: float(np.mean([r[k] for r in metrics if r['model'] == m]))
                     for k in ('ic', 'zeroForecastMse', 'grossForwardTopBottomSpread')} for m in MODELS}
    for model in GROUPS:
        aggregate[model]['mse'] = float(np.mean([r['mse'] for r in metrics if r['model'] == model]))
    folds = sorted({r['fold'] for r in metrics})
    fold_ic = {m: {fold: float(np.mean([r['ic'] for r in metrics if r['model'] == m and r['fold'] == fold]))
                   for fold in folds} for m in MODELS}
    intervals, diagnostics = {}, {}
    for block in protocol['uncertainty']['calendarBlockMonths']:
        ci, report, draws = bootstrap(predictions, protocol['uncertainty'], symbols, block)
        intervals[str(block)], diagnostics[str(block)] = ci.tolist(), report
        write_csv(output / f'bootstrap-{block}m.csv', [{'replicate': i, 'technicalVsMomentum': float(v[0]),
                                                       'combinedVsTechnical': float(v[1])} for i, v in enumerate(draws)])
    claims = []
    for i, (model, reference) in enumerate(CLAIMS):
        bounds = {block: values[i] for block, values in intervals.items()}
        positive = sum(fold_ic[model][fold] > fold_ic[reference][fold] for fold in folds)
        rejected_ok = all(d['rejectionFraction'] <= protocol['uncertainty']['maximumRejectionFraction'] for d in diagnostics.values())
        passed = claim_passes(bounds, positive, len(folds), protocol['gate']) and rejected_ok
        claims.append({'model': model, 'reference': reference, 'meanIcGain': aggregate[model]['ic'] - aggregate[reference]['ic'],
                       'intervals': bounds, 'positiveHalfYears': positive, 'passesFixedGate': passed})
    technical, combined = claims[0]['passesFixedGate'], all(c['passesFixedGate'] for c in claims)
    decision = 'CombinedExploratoryCandidate' if combined else 'TechnicalExploratoryCandidate' if technical else 'NoCandidatePassesFixedGate'
    summary = {'scope': protocol['scope'], 'rows': len(predictions), 'dates': len(calendar),
               'registeredIssuerCount': len(symbols), 'evaluationIssuerCount': len({r['symbol'] for r in predictions}),
               'fits': supports, 'metrics': aggregate, 'halfYearIc': fold_ic, 'claims': claims,
               'bootstrap': diagnostics, 'decision': decision, 'freshConfirmation': False,
               'noTuning': True, 'noPromotion': True, 'noStrategyPnl': True, 'noProductionExpertAudit': True}
    write_json(output / 'summary.json', summary)
    print(json.dumps(summary, indent=2), flush=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ('protocol', 'qualified', 'receipt', 'inputs', 'output'):
        parser.add_argument(name, type=Path)
    args = parser.parse_args()
    run(args.protocol, args.qualified, args.receipt, args.inputs, args.output)
