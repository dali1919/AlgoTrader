#!/usr/bin/env python3
"""Summarize a native-validated prospective ledger export at fixed registered checkpoints."""
import argparse
from collections import Counter
import importlib.util
import json
from pathlib import Path
import numpy as np

SPEC = importlib.util.spec_from_file_location('native_walk_forward_metrics', Path(__file__).with_name('analyze-native-walk-forward.py'))
METRICS = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(METRICS)
AuditError = METRICS.AuditError
require = METRICS.require
CLASSES = ['StrongBearish', 'Bearish', 'Neutral', 'Bullish', 'StrongBullish']


def unique(rows):
    result = {row['session']: row for row in rows}
    require(len(result) == len(rows), 'DuplicateProspectiveDate')
    return result


def analyze(snapshot):
    schedule = snapshot['schedule']
    require(len(schedule) == 126 and len(unique(schedule)) == 126
            and [day['session'] for day in schedule] == sorted(day['session'] for day in schedule)
            and snapshot['predictiveValidation'] == 'NotEstablished' and snapshot['usage'] == 'ResearchOnly', 'CampaignContract')
    panels, outcomes = unique(snapshot['panels']), unique(snapshot['outcomes'])
    require(set(outcomes) <= set(panels) <= set(day['session'] for day in schedule), 'OutcomeWithoutIssuedDecision')
    counts = Counter(day['status'] for day in schedule)
    report = dict(status='AwaitingCheckpoint63', predictiveValidation='NotEstablished', usage='ResearchOnly',
                  asOf=snapshot['asOf'], scheduledDates=126, issuedDates=len(panels), scoredDates=len(outcomes),
                  scheduleStatuses=dict(counts), checkpoints=[63, 126], modelId=snapshot.get('modelId'),
                  ledgerHead=snapshot.get('ledgerHead'), noPromotion=True)
    final_due = METRICS.timestamp(snapshot['asOf']) >= METRICS.timestamp(schedule[-1]['labelClose'])
    if final_due and (len(outcomes) != 126 or any(day['status'] != 'MatureScored' for day in schedule)):
        return dict(report, status='IncompleteCoverage')
    checkpoint = 126 if all(day['status'] == 'MatureScored' for day in schedule) else 63
    chosen = schedule[:checkpoint]
    if any(day['status'] != 'MatureScored' for day in chosen):
        return report
    probabilities, frequency, momentum, labels, symbols, dates = [], [], [], [], [], []
    panel_symbols = None
    for day in chosen:
        panel, outcome = panels[day['session']], outcomes[day['session']]
        rows = panel['predictions']
        current_symbols = [row['request']['symbol'] for row in rows]
        require(len(current_symbols) == 16 and len(set(current_symbols)) == 16, 'IncompleteOrDuplicateAssets')
        panel_symbols = panel_symbols or current_symbols
        require(current_symbols == panel_symbols and len(outcome['sources']) == 16
                and len(outcome['labels']) == len(outcome['netReturns']) == 16
                and len(panel['frequency']) == len(panel['momentum']) == 16, 'PairedPanelContract')
        # The native adapter has already verified source/model hashes, strict availability, receipts,
        # complete five-session calendar and unchanged split-adjusted prefix. Independently replay the target here.
        for index, row in enumerate(rows):
            source = outcome['sources'][index]['series']
            require(source['symbol'] == current_symbols[index], 'TargetAssetPairing')
            issued_bars = row['input']['series']['bars']
            future = [bar for bar in source['bars'] if bar['session'] > day['session']][:5]
            require(len(future) == 5 and source['bars'][:len(issued_bars)] == issued_bars
                    and METRICS.timestamp(outcome['recordedAt']) >= METRICS.timestamp(day['labelClose']), 'PrematureOrChangedOutcome')
            target = future[4]['close'] / future[0]['open'] * .998 - 1
            label = METRICS.classify(target, [-.03, -.01, .01, .03])
            require(np.isfinite(target) and abs(target - outcome['netReturns'][index]) < 1e-12
                    and label == outcome['labels'][index], 'NativeTargetReplayMismatch')
            probabilities.append([row['forecast']['horizons'][0]['probabilities'][name] for name in CLASSES])
            frequency.append(panel['frequency'][index])
            momentum.append(panel['momentum'][index])
            labels.append(label)
            symbols.append(current_symbols[index])
            dates.append(day['session'])
    loss, brier = METRICS.scores(probabilities, labels)
    report.update(checkpointDates=checkpoint, observations=len(labels), logLoss=float(loss.mean()),
                  brier=float(brier.mean()), calibration=METRICS.calibration(probabilities, labels), references={},
                  perAsset={symbol: {'logLoss': float(loss[np.asarray(symbols) == symbol].mean()),
                                     'brier': float(brier[np.asarray(symbols) == symbol].mean())} for symbol in panel_symbols})
    for name, values in [('frequency', frequency), ('momentum', momentum)]:
        reference_loss, reference_brier = METRICS.scores(values, labels)
        _, gains = METRICS.date_means(dates, symbols, reference_loss - loss, panel_symbols)
        result = dict(logLoss=float(reference_loss.mean()), brier=float(reference_brier.mean()),
                      logLossGain=float(gains.mean()), brierGain=float((reference_brier - brier).mean()))
        if checkpoint == 126:
            result.update(logLossGainInterval=METRICS.block_interval(gains, 20, 5000, 1919, .05 / 2),
                          positiveStabilityBlocks=sum(float(gains[start:start+42].mean()) > 0 for start in [0, 42, 84]))
        report['references'][name] = result
    if checkpoint == 63:
        report['status'] = 'DescriptiveCheckpoint63'
    else:
        passed = all(row['logLossGainInterval']['status'] == 'Estimated' and row['logLossGainInterval']['lower'] > 0
                     and row['brierGain'] >= 0 and row['positiveStabilityBlocks'] == 3 for row in report['references'].values())
        report['status'] = 'ProspectiveReplicationGatePass' if passed else 'ProspectiveReplicationGateNotPassed'
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('native_snapshot', type=Path)
    parser.add_argument('new_report', type=Path)
    args = parser.parse_args()
    report = analyze(json.loads(args.native_snapshot.read_text()))
    with args.new_report.open('x') as output:
        json.dump(report, output, indent=2, allow_nan=False)
        output.write('\n')
    print(report['status'])


if __name__ == '__main__':
    main()
