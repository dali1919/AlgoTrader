#!/usr/bin/env python3
"""Audit exact native pairing and assess the registered corporate-feature increment."""
import argparse
from collections import defaultdict
import importlib.util
import json
from pathlib import Path
import numpy as np

SPEC = importlib.util.spec_from_file_location('native_probability_metrics', Path(__file__).with_name('analyze-native-walk-forward.py'))
METRICS = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(METRICS)
AuditError = METRICS.AuditError
require = METRICS.require
VARIANTS = ['technical', 'technicalAvailability', 'corporate', 'combined', 'frequency', 'momentum']


def analyze(rows, baseline, horizon='Short'):
    require(horizon in ['Short', 'Medium', 'Long'], 'ExplicitSupportedHorizon')
    sessions = {'Short': 5, 'Medium': 63, 'Long': 252}[horizon]
    block = {'Short': 20, 'Medium': 63, 'Long': 252}[horizon]
    comparisons_count = 2 if horizon == 'Short' else 4
    require(all(row.get('horizon', horizon) == horizon and row.get('horizonSessions', sessions) == sessions for row in baseline), 'CrossHorizonBaseline')
    key = lambda row: (row['symbol'], METRICS.timestamp(row['asOf']))
    original = {key(row): row for row in baseline}
    observed = {key(row): row for row in rows}
    require(rows and len(original) == len(baseline) and len(observed) == len(rows) and set(original) == set(observed), 'ExactOriginalNativeSupport')
    rows = sorted(rows, key=lambda row: (METRICS.timestamp(row['asOf']), row['symbol']))
    parity = 0.
    for row in rows:
        source = original[key(row)]
        require(row['class'] == source['class'] and row['nativeModelId'] == source['modelId']
                and row['sourceSha256'] == source['featureSourceSha256']
                and METRICS.timestamp(row['labelEndAt']) == METRICS.timestamp(source['labelEndAt'])
                and METRICS.timestamp(row['labelEndAt']) <= METRICS.timestamp('2026-10-29T00:00:00Z'), 'NativeIdentityOrTargetMismatch')
        for field, reference in [('technical', 'probabilities'), ('frequency', 'frequencyProbabilities'), ('momentum', 'momentumProbabilities')]:
            require(len(row[field]) == len(source[reference]) == 5, 'NativeProbabilityDimensions')
            error = float(np.max(np.abs(np.asarray(row[field]) - np.asarray(source[reference]))))
            require(error <= 1e-12, 'NativeProbabilityParity')
            parity = max(parity, error)
    labels = [row['class'] for row in rows]
    dates = [row['asOf'] for row in rows]
    symbols = [row['symbol'] for row in rows]
    panel = sorted(set(symbols))
    require(len(panel) == 16, 'ExactSixteenAssetPanel')
    results, losses, briers = {}, {}, {}
    for variant in VARIANTS:
        loss, brier = METRICS.scores([row[variant] for row in rows], labels)
        unique_dates, mean_loss = METRICS.date_means(dates, symbols, loss, panel)
        _, mean_brier = METRICS.date_means(dates, symbols, brier, panel)
        losses[variant], briers[variant] = loss, brier
        results[variant] = dict(logLoss=float(mean_loss.mean()), brier=float(mean_brier.mean()),
                                calibration=METRICS.calibration([row[variant] for row in rows], labels))
    folds = sorted(set(row['fold'] for row in rows))
    comparisons = {}
    for control in ['technical', 'technicalAvailability']:
        _, gains = METRICS.date_means(dates, symbols, losses[control] - losses['combined'], panel)
        interval = METRICS.block_interval(gains, block, 5000, 1919, .05 / comparisons_count)
        by_fold = {fold: float(np.mean([losses[control][index] - losses['combined'][index]
                                      for index, row in enumerate(rows) if row['fold'] == fold])) for fold in folds}
        comparisons[control] = dict(logLossGain=float(gains.mean()), relativeLogLossGain=float(gains.mean()/results[control]['logLoss']),
                                    brierGain=float((briers[control] - briers['combined']).mean()), interval=interval,
                                    foldGains=by_fold, positiveFolds=sum(gain > 0 for gain in by_fold.values()))
    joint_positive = sum(all(values['foldGains'][fold] > 0 for values in comparisons.values()) for fold in folds)
    insufficient = any(values['interval']['status'] != 'Estimated' for values in comparisons.values())
    passed = not insufficient and joint_positive / len(folds) >= .75 and all(
        values['interval']['lower'] > 0 and values['brierGain'] >= 0 for values in comparisons.values())
    return dict(status='InsufficientIndependentHistory' if insufficient else 'ExploratoryIncrementalGatePass' if passed else 'NoEstablishedIncrementalEvidence',
                horizon=horizon, horizonSessions=sessions, familyComparisons=comparisons_count,
                predictiveValidation='NotEstablished', observationsPerVariant=len(rows), modelPredictions=len(rows)*4,
                dates=len(unique_dates), assets=len(panel), folds=len(folds), nativeControlMaxError=parity,
                metrics=results, primaryComparisons=comparisons, jointPositiveFolds=joint_positive,
                perAsset={symbol: {variant: dict(logLoss=float(losses[variant][np.asarray(symbols) == symbol].mean()),
                                               brier=float(briers[variant][np.asarray(symbols) == symbol].mean())) for variant in VARIANTS} for symbol in panel},
                limitations=['Reused historical development corpus', 'Fixed surviving panel', 'Current SEC captures and revised historical data',
                             'Filed-date next-day approximation, not historical ingestion proof', 'No economic trading performance or promotion'])


def verify_replay(report, native):
    if report.get('horizon', 'Short') != 'Short':
        require(native.get('horizon') == report['horizon'] and native.get('horizonSessions') == report['horizonSessions']
                and native.get('targetId'), 'CrossHorizonNativeReplay')
    require(native['status'] == 'Verified' and native['verifiedObservationsPerVariant'] == report['observationsPerVariant']
            and native['maximumProbabilityError'] <= 1e-12, 'IncompleteNativeReplay')
    for variant in ['technical', 'technicalAvailability', 'corporate', 'combined']:
        original = native['metrics'][variant[0].upper()+variant[1:]]
        for metric in ['logLoss', 'brier']:
            require(abs(original[metric] - report['metrics'][variant][metric]) <= 1e-12, 'NativeMetricReplayMismatch')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('study', type=Path)
    parser.add_argument('native_baseline', type=Path)
    parser.add_argument('new_report', type=Path)
    args = parser.parse_args()
    registration = json.loads((args.study/'registration.json').read_text())
    horizon = registration.get('horizon', 'Short')
    rows = json.loads((args.study/'observations.json').read_text())
    baseline = [row for row in map(json.loads, (args.native_baseline/'observations.jsonl').read_text().splitlines())
                if row['horizon'] == horizon and row['algorithm'] == 'LightGbm']
    result = analyze(rows, baseline, horizon=horizon)
    native = json.loads((args.study/'verification.json').read_text())
    verify_replay(result, native)
    result['nativeReplay'] = native
    with args.new_report.open('x') as output:
        json.dump(result, output, indent=2, allow_nan=False)
        output.write('\n')
    print(result['status'])
    for name in VARIANTS:
        print(name, 'logLoss=', result['metrics'][name]['logLoss'], 'Brier=', result['metrics'][name]['brier'])


if __name__ == '__main__':
    main()
