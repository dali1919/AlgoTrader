#!/usr/bin/env python3
"""Independently audit native rows/references and summarize the frozen development study."""
import argparse
from collections import defaultdict
from datetime import datetime
import hashlib
import json
import math
from pathlib import Path
import re
import numpy as np


class AuditError(ValueError):
    pass


def require(value, reason):
    if not value:
        raise AuditError(reason)


def classify(value, boundaries):
    return int(np.searchsorted(boundaries, value, side='left'))


def bucket(value):
    return 0 if np.float32(value) <= np.float32(-.02) else 2 if np.float32(value) >= np.float32(.02) else 1


def scores(probabilities, labels):
    p = np.asarray(probabilities, dtype=float)
    y = np.asarray(labels, dtype=int)
    require(p.shape == (len(y), 5) and np.isfinite(p).all() and ((p >= 0) & (p <= 1)).all()
            and np.allclose(p.sum(axis=1), 1, atol=1e-9, rtol=0) and ((y >= 0) & (y <= 4)).all(), 'ProbabilityContract')
    return -np.log(np.maximum(1e-15, p[np.arange(len(y)), y])), ((p - np.eye(5)[y]) ** 2).sum(axis=1)


def date_means(dates, symbols, values, panel):
    grouped = defaultdict(list)
    for date, symbol, value in zip(dates, symbols, values):
        grouped[date].append((symbol, value))
    result = []
    for date in sorted(grouped):
        rows = grouped[date]
        require(len(rows) == len(panel) and sorted(x[0] for x in rows) == sorted(panel), 'IncompleteOrDuplicatedDatePanel')
        result.append(float(np.mean([x[1] for x in rows])))
    return sorted(grouped), np.asarray(result)


def block_interval(values, block, draws, seed, alpha):
    values = np.asarray(values, dtype=float)
    require(values.ndim == 1 and np.isfinite(values).all() and block > 0, 'PairedLossDifferences')
    result = {'dates': len(values), 'blockSessions': block, 'blockEquivalents': len(values) / block}
    if len(values) < 4 * block:
        return dict(result, status='InsufficientIndependentHistory')
    rng = np.random.default_rng(seed)
    starts = rng.integers(0, len(values), size=(draws, math.ceil(len(values) / block)))
    indices = ((starts[:, :, None] + np.arange(block)) % len(values)).reshape(draws, -1)[:, :len(values)]
    sampled = values[indices].mean(axis=1)
    lower, upper = np.quantile(sampled, [alpha / 2, 1 - alpha / 2], method='linear')
    return dict(result, status='Estimated', mean=float(values.mean()), lower=float(lower), upper=float(upper),
                draws=draws, seed=seed, perComparisonAlpha=alpha)


def calibration(probabilities, labels):
    p = np.asarray(probabilities)
    y = np.asarray(labels)
    all_bins, errors = [], []
    for label in range(5):
        assigned = np.minimum((p[:, label] * 10).astype(int), 9)
        bins, ece = [], 0.
        for index in range(10):
            mask = assigned == index
            count = int(mask.sum())
            if count:
                forecast, observed = float(p[mask, label].mean()), float((y[mask] == label).mean())
                ece += count / len(y) * abs(forecast - observed)
                bins.append({'bin': index, 'count': count, 'meanProbability': forecast, 'observedFrequency': observed})
        all_bins.append({'class': label, 'bins': bins, 'ece': ece})
        errors.append(ece)
    return {'macroEce': float(np.mean(errors)), 'classes': all_bins}


def timestamp(value):
    return datetime.fromisoformat(value.replace('Z', '+00:00'))


def native_o(value):
    value = value.replace('Z', '+00:00')
    match = re.fullmatch(r'(.*T\d\d:\d\d:\d\d)(?:\.(\d+))?([+-]\d\d:\d\d)', value)
    require(match is not None, 'NativeTimestampFormat')
    return match[1] + '.' + (match[2] or '').ljust(7, '0') + match[3]


def row_id(row):
    return f"{row['symbol']}|{native_o(row['asOf'])}|{native_o(row['labelEndAt'])}|{row['class']}"


def independent_rows(series, horizon, boundaries):
    result = []
    for item in series:
        bars = item['bars']
        for i in range(219, len(bars) - horizon):
            forward = bars[i + horizon]['close'] / bars[i + 1]['open'] * (1 - 20 / 10000) - 1
            result.append({'symbol': item['symbol'], 'asOf': bars[i]['availableAt'],
                           'labelEndAt': bars[i + horizon]['availableAt'], 'forwardReturn': forward,
                           'class': classify(forward, boundaries),
                           'return60': float(np.float32(bars[i]['close'] / bars[i - 60]['close'] - 1))})
    return result


def bind_model(row, model):
    require(row['modelId'] == model['id']
            and row['trainingKnowledgeThrough'] == model['trainingKnowledgeThrough']
            and row['calibrationKnowledgeThrough'] == model['calibrationKnowledgeThrough'], 'PredictionModelBinding')


def audit(study, protocol, observations):
    series = json.loads((study / 'source-series.json').read_text())
    require(sorted(x['symbol'] for x in series) == sorted(protocol['symbols']), 'FrozenPanelMismatch')
    cells = json.loads((study / 'cells.json').read_text())
    cache, truth, supports = {}, {}, {}
    for horizon in protocol['horizons']:
        name = horizon['name']
        rows = independent_rows(series, horizon['horizonSessions'], horizon['boundaries'])
        truth[name] = {(x['symbol'], timestamp(x['asOf'])): x for x in rows}
        for path in sorted(study.glob(name + '-*-partitions.json')):
            native = json.loads(path.read_text())
            support = native['support']
            fold = path.name.split('-')[1]
            train = [r for r in rows if timestamp(r['asOf']) < timestamp(support['calibrationStart'])
                     and timestamp(r['labelEndAt']) < timestamp(support['calibrationStart'])]
            cal = [r for r in rows if timestamp(support['calibrationStart']) <= timestamp(r['asOf']) < timestamp(support['testStart'])
                   and timestamp(r['labelEndAt']) < timestamp(support['testStart'])]
            test = [r for r in rows if timestamp(support['testStart']) <= timestamp(r['asOf']) < timestamp(support['testEnd'])
                    and timestamp(r['labelEndAt']) <= timestamp(protocol['evaluationCutoff'])]
            for key, group in [('train', train), ('calibration', cal), ('test', test)]:
                members = sorted(row_id(r) for r in group)
                require(members == native[key], 'NativePartitionMembershipMismatch:' + name + ':' + fold + ':' + key)
                digest = hashlib.sha256('\n'.join(members).encode()).hexdigest().upper()
                require(digest == support[key + 'MembershipSha256'], 'NativePartitionHashMismatch')
            frequency = {}
            for symbol in protocol['symbols']:
                labels = [r['class'] for r in train if r['symbol'] == symbol]
                frequency[symbol] = np.bincount(labels, minlength=5) / len(labels) if labels else None
            counts = np.ones((3, 5))
            for row in train:
                counts[bucket(row['return60']), row['class']] += 1
            momentum = counts / counts.sum(axis=1, keepdims=True)
            cache[name, fold] = frequency, momentum
            supports[name, fold] = support
    max_return_error, max_momentum_error = 0., 0.
    models = {cell['id']: json.loads((study / (cell['id'] + '.model.json')).read_text())
              for cell in cells if cell['status'] == 'Evaluated'}
    seen = set()
    for row in observations:
        bind_model(row, models[row['horizon'] + '-' + row['fold'] + '-' + row['algorithm']])
        key = row['horizon'], row['algorithm'], row['symbol'], row['asOf']
        require(key not in seen, 'DuplicatedPrediction')
        seen.add(key)
        target = truth[row['horizon']][row['symbol'], timestamp(row['asOf'])]
        error = abs(row['forwardReturn'] - target['forwardReturn'])
        max_return_error = max(max_return_error, error)
        require(error < 1e-12 and target['class'] == row['class'], 'NativeTargetOrClassMismatch')
        require(abs(row['return60'] - target['return60']) < 1e-6, 'NativeMomentumFeatureMismatch')
        frequency, momentum = cache[row['horizon'], row['fold']]
        require(np.allclose(frequency[row['symbol']], row['frequencyProbabilities'], atol=1e-14, rtol=0), 'FrequencyReferenceMismatch')
        expected = momentum[bucket(target['return60'])]
        max_momentum_error = max(max_momentum_error, float(np.max(abs(expected - row['momentumProbabilities']))))
        require(np.allclose(expected, row['momentumProbabilities'], atol=1e-14, rtol=0), 'MomentumReferenceMismatch')
        support = supports[row['horizon'], row['fold']]
        require(timestamp(row['trainingKnowledgeThrough']) < timestamp(support['calibrationStart'])
                and timestamp(row['calibrationKnowledgeThrough']) < timestamp(support['testStart'])
                and timestamp(row['asOf']) > timestamp(row['calibrationKnowledgeThrough']), 'ModelKnowledgeLeakage')
        require(np.allclose(row['probabilities'], row['calibratedProbabilities'], atol=1e-14, rtol=0), 'UnregisteredCalibrationVariant')
    evaluated = {c['id'] for c in cells if c['status'] == 'Evaluated'}
    require({r['horizon'] + '-' + r['fold'] + '-' + r['algorithm'] for r in observations} == evaluated, 'EvaluatedCellCoverage')
    require(len(observations) == sum(c['support']['matureTestRows'] for c in cells if c['status'] == 'Evaluated'), 'MaturePredictionCoverage')
    return {'status': 'Passed', 'observations': len(observations), 'partitions': len(cache),
            'independentMaxReturnError': max_return_error, 'independentMaxMomentumProbabilityError': max_momentum_error,
            'target': 'Next native open to horizon close, split-adjusted, excluding dividends, 20 bps cost',
            'nativeModelsReopenedAndIdentitiesChecked': True}, cells


def native_metric_audit(study, observations):
    native = json.loads((study / 'native-evaluation.json').read_text())
    grouped = defaultdict(list)
    for row in observations:
        grouped[row['horizon'], row['algorithm'], row['fold']].append(row)
    require(len(native) == len(grouped), 'NativeMetricCellCoverage')
    maximum = 0.
    for evaluation in native:
        algorithm = 'LogisticRegression' if evaluation['algorithm'] == 0 else 'LightGbm'
        rows = grouped[evaluation['horizon'], algorithm, evaluation['fold']]
        require(len(rows) == evaluation['rows'] and all(row['modelId'] == evaluation['modelId'] for row in rows), 'NativeMetricModelCoverage')
        labels = np.array([row['class'] for row in rows])
        model_ll, model_brier = scores(np.array([row['probabilities'] for row in rows]), labels)
        reference_ll, reference_brier = scores(np.array([row['frequencyProbabilities'] for row in rows]), labels)
        for expected, actual in [(model_ll.mean(), evaluation['logLoss']), (model_brier.mean(), evaluation['brierScore']),
                                 (reference_ll.mean(), evaluation['baselineLogLoss']), (reference_brier.mean(), evaluation['baselineBrierScore'])]:
            error = abs(float(expected) - actual)
            maximum = max(maximum, error)
            require(error < 1e-12, 'NativeMetricMismatch')
    return {'cells': len(native), 'maximumAbsoluteMetricError': maximum, 'status': 'Passed'}


def summarize(study, protocol, output):
    observations = [json.loads(line) for line in (study / 'observations.jsonl').read_text().splitlines()]
    proof, cells = audit(study, protocol, observations)
    proof['nativeMetricCrossCheck'] = native_metric_audit(study, observations)
    output.mkdir(parents=True, exist_ok=False)
    grouped = defaultdict(list)
    for row in observations:
        grouped[row['horizon'], row['algorithm']].append(row)
    results = []
    uncertainty = protocol['uncertainty']
    for (horizon, algorithm), rows in sorted(grouped.items()):
        labels = np.array([r['class'] for r in rows])
        dates, symbols = [r['asOf'] for r in rows], [r['symbol'] for r in rows]
        block = next(h['blockSessions'] for h in protocol['horizons'] if h['name'] == horizon)
        metrics, vectors = {}, {}
        for name, field in [('model', 'probabilities'), ('frequency', 'frequencyProbabilities'), ('momentum', 'momentumProbabilities')]:
            p = np.array([r[field] for r in rows])
            ll, brier = scores(p, labels)
            dates_sorted, daily_ll = date_means(dates, symbols, ll, protocol['symbols'])
            _, daily_brier = date_means(dates, symbols, brier, protocol['symbols'])
            vectors[name] = ll, brier, daily_ll, daily_brier
            confusion = np.zeros((5, 5), dtype=int)
            np.add.at(confusion, (labels, p.argmax(axis=1)), 1)
            metrics[name] = {'logLoss': float(daily_ll.mean()), 'brier': float(daily_brier.mean()),
                             'calibration': calibration(p, labels), 'confusionMatrix': confusion.tolist()}
        comparisons = {}
        for reference in ('frequency', 'momentum'):
            diff = vectors[reference][2] - vectors['model'][2]
            comparisons[reference] = {'logLossImprovement': float(diff.mean()),
                                     'brierImprovement': float((vectors[reference][3] - vectors['model'][3]).mean()),
                                     'interval': block_interval(diff, block, uncertainty['draws'], uncertainty['seed'],
                                                                uncertainty['familyAlpha'] / uncertainty['familyComparisons'])}
        quarters = []
        for fold in sorted({r['fold'] for r in rows}):
            mask = np.array([r['fold'] == fold for r in rows])
            quarters.append({'fold': fold, 'rows': int(mask.sum()), 'improvementAgainstBoth':
                             all(float((vectors[ref][0][mask] - vectors['model'][0][mask]).mean()) > 0 for ref in ('frequency', 'momentum')),
                             'logLossImprovement': {ref: float((vectors[ref][0][mask] - vectors['model'][0][mask]).mean()) for ref in ('frequency', 'momentum')}})
        complete = not any(c['status'] == 'InsufficientClassSupport' for c in cells if c['id'].startswith(horizon + '-') and c['id'].endswith('-' + algorithm))
        estimated = all(c['interval']['status'] == 'Estimated' for c in comparisons.values())
        stable = sum(q['improvementAgainstBoth'] for q in quarters) / len(quarters)
        passes = complete and estimated and stable >= .75 and all(c['interval']['lower'] > 0 and c['brierImprovement'] >= 0 for c in comparisons.values())
        decision = ('IncompleteModelSupport' if not complete else 'InsufficientIndependentHistory' if not estimated
                    else 'ExploratoryDevelopmentGatePass' if passes else 'DevelopmentGateNotPassed')
        assets = []
        for symbol in protocol['symbols']:
            mask = np.array([r['symbol'] == symbol for r in rows])
            assets.append({'symbol': symbol, 'rows': int(mask.sum()), 'modelLogLoss': float(vectors['model'][0][mask].mean()),
                           'logLossImprovement': {ref: float((vectors[ref][0][mask] - vectors['model'][0][mask]).mean()) for ref in ('frequency', 'momentum')}})
        results.append({'horizon': horizon, 'algorithm': algorithm, 'rows': len(rows), 'dates': len(dates_sorted),
                        'metrics': metrics, 'comparisons': comparisons, 'quarters': quarters, 'assets': assets,
                        'positiveQuarterFractionAgainstBoth': stable, 'completeMatureModelSupport': complete,
                        'decision': decision, 'predictiveValidation': 'NotEstablished'})
    report = {'protocolId': protocol['id'], 'predictiveValidation': 'NotEstablished', 'researchOnly': True,
              'confirmatoryEvidence': False, 'audit': proof, 'cells': cells, 'results': results,
              'sourceTemporalMode': 'HistoricalReconstruction', 'universe': 'Fixed reused panel; historical investability not established'}
    (output / 'report.json').write_text(json.dumps(report, indent=2, allow_nan=False) + '\n')
    lines = ['# Native walk-forward development evaluation', '',
             'Retrospective reconstructed study on reused history. PredictiveValidation=NotEstablished. No promotion.', '',
             '| Horizon | Algorithm | Dates | Model LL | Frequency LL | Momentum LL | Model Brier | Decision |',
             '|---|---|---:|---:|---:|---:|---:|---|']
    for r in results:
        m = r['metrics']
        lines.append(f"| {r['horizon']} | {r['algorithm']} | {r['dates']} | {m['model']['logLoss']:.6f} | {m['frequency']['logLoss']:.6f} | {m['momentum']['logLoss']:.6f} | {m['model']['brier']:.6f} | {r['decision']} |")
    (output / 'report.md').write_text('\n'.join(lines) + '\n')
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('study', type=Path)
    parser.add_argument('protocol', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    report = summarize(args.study, json.loads(args.protocol.read_text()), args.output)
    print(json.dumps({'audit': report['audit'], 'results': [{k:r[k] for k in ['horizon', 'algorithm', 'rows', 'dates', 'decision']} for r in report['results']]}, indent=2))


if __name__ == '__main__':
    main()
