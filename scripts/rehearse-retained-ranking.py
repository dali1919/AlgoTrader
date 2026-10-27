#!/usr/bin/env python3
"""Offline historical operational rehearsal. Injected time is never prospective evidence."""
import argparse
import importlib.util
import json
import math
from datetime import datetime, timedelta, timezone
from pathlib import Path
from zoneinfo import ZoneInfo

SPEC = importlib.util.spec_from_file_location('ranking', Path(__file__).with_name('ranking-prospective.py'))
R = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(R)
ROOT = Path(__file__).resolve().parents[1]


def run(inputs, output, source_commit):
    inputs, output = Path(inputs), Path(output)
    # Preserve and verify every original chart against the inherited capture manifest.
    manifest = R.load(inputs / 'manifest.json')
    expected = {r['path']: r['sha256'] for r in manifest}
    policy = R.load(ROOT / 'research/prospective-ranking/policy.v1.json')
    documents, hashes = {}, {}
    for issuer in policy['issuers']:
        relative = issuer['symbol'] + '/chart.json'
        path = inputs / relative
        if R.file_hash(path) != expected[relative]:
            raise ValueError('Retained source changed: ' + relative)
        documents[issuer['symbol']] = R.load(path)['chart']['result'][0]
        hashes[relative] = expected[relative]
    def dates(document):
        return [datetime.fromtimestamp(t, timezone.utc).date().isoformat() for t in document['timestamp']]
    calendar_dates = dates(documents[policy['issuers'][0]['symbol']])
    decision_session = '2026-02-27'
    i = calendar_dates.index(decision_session)
    start, end = i-252, i+63
    sessions = []
    for date in calendar_dates[start:end+1]:
        local = datetime.fromisoformat(date).replace(tzinfo=ZoneInfo('America/New_York'))
        sessions.append({'session': date, 'openAt': local.replace(hour=9, minute=30).astimezone(timezone.utc).isoformat(),
                         'closeAt': local.replace(hour=16).astimezone(timezone.utc).isoformat()})
    # This convention is declared, not an independent exchange/early-close qualification.
    calendar = {'sessions': sessions, 'evidence': {'kind': 'RetainedVendorSessionReconstruction',
                'manifestSha256': R.file_hash(inputs/'manifest.json'), 'limitation': '16:00 NY convention; no exchange-authoritative early-close proof'}}
    all_series = {}
    for symbol, document in documents.items():
        if document['meta']['symbol'] != symbol or document['meta']['currency'] != 'USD':
            raise ValueError('Source identity mismatch')
        source_dates = dates(document)
        if [d for d in source_dates if sessions[0]['session'] <= d <= sessions[-1]['session']] != [s['session'] for s in sessions]:
            raise ValueError('Issuer calendar mismatch')
        # Avoid assigning raw semantics to Yahoo split-adjusted prices: this rehearsal
        # requires an action-free retained window and no subsequent retained split.
        actions = []
        for kind in ('splits', 'capitalGains'):
            for event in document.get('events', {}).get(kind, {}).values():
                date = datetime.fromtimestamp(event['date'], timezone.utc).date().isoformat()
                if date >= sessions[0]['session']:
                    actions.append(date)
        if actions:
            raise ValueError('Rehearsal raw-basis assurance blocked by retained action: ' + symbol)
        cash = {}
        for event in document.get('events', {}).get('dividends', {}).values():
            date = datetime.fromtimestamp(event['date'], timezone.utc).date().isoformat()
            cash[date] = cash.get(date, 0.) + event['amount']
        quote = document['indicators']['quote'][0]
        lookup = {d: j for j, d in enumerate(source_dates)}
        bars = []
        for session in sessions:
            date = session['session']
            j = lookup[date]
            bar = {'session': date, 'availableAt': session['closeAt'],
                   **{k: quote[k][j] for k in ('open', 'high', 'low', 'close')},
                   'cash': cash.get(date, 0.), 'split': 1., 'action': 'None'}
            bars.append(bar)
        all_series[symbol] = bars
    output.mkdir(parents=True, exist_ok=False)
    R.write(output/'calendar.json', calendar)
    decision = R.utc(sessions[252]['closeAt'])+timedelta(hours=1)
    R.register(ROOT/'research/prospective-ranking/policy.v1.json', ROOT/'research/new-panel-ranking/results/2026-models.json',
               output/'calendar.json', output/'journal', source_commit, now=decision-timedelta(days=1))
    def snapshot(name, series, at):
        path, receipt = output/(name+'.json'), output/(name+'-receipt.json')
        R.write(path, {'currency': 'USD', 'priceConvention': 'RawUnadjusted', 'series': series,
                      'capturedAt': at.isoformat(), 'reconstructionOnly': True, 'sourceHashes': hashes})
        R.write(receipt, {'snapshotSha256': R.file_hash(path), 'calendarSha256': R.file_hash(output/'calendar.json'),
                         'status': 'ReviewedNormalizedCapture', 'evidence': {'reconstructionOnly': True,
                         'sourceHashes': hashes, 'availability': 'Simulated close availability; original capture occurred later'}})
        return path, receipt
    p, r = snapshot('decision', {s: b[:253] for s, b in all_series.items()}, decision-timedelta(minutes=30))
    R.record_forecast(output/'journal', decision_session, p, r, now=decision+timedelta(seconds=1))
    R.read_journal(output/'journal')  # Reopen persisted evidence before settlement.
    maturity = R.utc(sessions[-1]['closeAt'])+timedelta(hours=1)
    p, r = snapshot('mature', all_series, maturity)
    R.record_outcomes(output/'journal', p, r, now=maturity)
    before = R.file_hash(output/'journal/events.jsonl')
    if R.record_outcomes(output/'journal', p, r, now=maturity) != 0 or R.file_hash(output/'journal/events.jsonl') != before:
        raise ValueError('Restart/idempotency failure')
    events = R.read_journal(output/'journal')
    outcome = events[-1]['Payload']
    independent = []
    for member in outcome['members']:
        bars = all_series[member['symbol']][253:]
        # Independent multiplicative gross-return reconstruction on action-free data.
        expected_return = bars[-1]['close']/bars[0]['open'] * math.prod(1+b['cash']/b['close'] for b in bars[1:])-1
        independent.append(abs(expected_return-member['grossReturn']))
    summary = {**R.report(output/'journal'), 'historicalRehearsalOnly': True, 'freshConfirmation': False,
               'decisionSession': decision_session, 'maturitySession': sessions[-1]['session'],
               'sourceManifestSha256': R.file_hash(inputs/'manifest.json'), 'sourceHashes': hashes,
               'maximumIndependentCashError': max(independent), 'restartIdempotencyPassed': True,
               'limitations': ['Later retained captures; simulated clocks and availability',
                               'Action-free retained window only; split/unsupported cases tested with synthetic fixtures',
                               'No live acquisition, independently verified calendar or prospective activation']}
    if outcome['status'] != 'Complete' or summary['maximumIndependentCashError'] > 1e-12:
        raise ValueError('Historical rehearsal failed')
    R.write(output/'summary.json', summary)
    return summary


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--inputs', type=Path, required=True)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--source-commit', required=True)
    args = parser.parse_args()
    print(json.dumps(run(args.inputs, args.output, args.source_commit), indent=2))
