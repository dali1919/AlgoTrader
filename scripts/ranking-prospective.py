#!/usr/bin/env python3
"""Frozen 63-session ranking research journal. No trading or predictive acceptance."""
import argparse
import hashlib
import importlib.util
import json
import math
import re
import statistics
from datetime import datetime, timedelta, timezone
from pathlib import Path

SPEC = importlib.util.spec_from_file_location('technical_journal', Path(__file__).with_name('technical-prospective.py'))
J = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(J)
load, file_hash, identity, utc = J.load, J.file_hash, J.identity, J.utc
journal_lock, append_event = J.journal_lock, J.append_event
FEATURES = ['cashReturn20', 'cashReturn60', 'cashLogVolatility20', 'cashMomentum252to21']


def finite(value, positive=False):
    return isinstance(value, (int, float)) and not isinstance(value, bool) and math.isfinite(value) and (not positive or value > 0)


def write(path, value):
    J.save(path, value)


def calendar_sessions(calendar):
    sessions = calendar['sessions']
    dates = [s['session'] for s in sessions]
    if not calendar.get('evidence') or dates != sorted(set(dates)) or not sessions:
        raise ValueError('Unique ordered evidence-backed exchange sessions required')
    previous = None
    for session in sessions:
        opening, closing = utc(session['openAt']), utc(session['closeAt'])
        if opening >= closing or closing.date().isoformat() != session['session'] or previous and opening <= previous:
            raise ValueError('Invalid exchange session times')
        previous = closing
    return sessions


def register(policy_path, models_path, calendar_path, output, source_commit, now=None):
    simulated = now is not None
    now = now or datetime.now(timezone.utc)
    policy, bundle, calendar = load(policy_path), load(models_path), load(calendar_path)
    if (policy.get('version') != 'prospective-ranking-63-v1' or policy.get('horizonSessions') != 63
            or policy.get('minimumNames') != 15 or policy.get('minimumSectors') != 6
            or policy.get('maximumRecordingDelaySeconds') != 43200
            or policy.get('decisionDelaySeconds') != 3600
            or policy.get('modelSha256') != file_hash(models_path)
            or policy.get('models') != ['Momentum', 'RidgeTechnical'] or policy.get('features') != FEATURES
            or policy.get('automaticTrading') is not False or policy.get('promotionAllowed') is not False
            or not policy.get('refit', '').startswith('None;')
            or not re.fullmatch('[0-9a-f]{40}', source_commit)
            or utc(policy['modelKnowledgeThrough']) >= now):
        raise ValueError('Fixed research-only protocol and mature model required')
    issuers = policy['issuers']
    if len(issuers) != 19 or len({r['symbol'] for r in issuers}) != 19 or any(not r['sector'] for r in issuers):
        raise ValueError('Nineteen unique declared issuer identities required')
    model = bundle['models']['RidgeTechnical']
    if (bundle['featureNames'][-4:] != FEATURES or any(len(model[k]) != 4 for k in ('mean', 'scale', 'coefficients'))
            or not finite(model['intercept']) or any(not finite(x) for k in ('mean', 'coefficients') for x in model[k])
            or any(not finite(x, True) for x in model['scale'])):
        raise ValueError('Invalid frozen technical model')
    calendar_sessions(calendar)
    output = Path(output)
    output.mkdir(parents=True, exist_ok=False)
    (output / 'captures').mkdir()
    write(output / 'modelset.json', {'featureNames': FEATURES, 'models': {'RidgeTechnical': model}})
    with (output / 'calendar.json').open('xb') as stream:
        stream.write(Path(calendar_path).read_bytes())
    registration = {'RecordedAtUtc': now.isoformat(), 'SourceCommit': source_commit, 'Policy': policy,
                    'ModelsetSha256': file_hash(output / 'modelset.json'), 'CalendarSha256': file_hash(output / 'calendar.json'),
                    'OriginalModelSha256': file_hash(models_path), 'PolicySha256': file_hash(policy_path),
                    'ScriptSha256': file_hash(Path(__file__)), 'JournalScriptSha256': file_hash(Path(J.__file__)),
                    'PredictiveValidation': 'NotEstablished', 'ScientificGatePassed': False,
                    'Status': 'OperationalResearchRegistration', 'NoAutomaticTrading': True,
                    'ClockMode': 'SimulatedClockRehearsal' if simulated else 'ActualUtc'}
    write(output / 'registration.json', registration)
    return registration


def read_journal(directory):
    directory = Path(directory)
    registration = load(directory / 'registration.json')
    if (file_hash(directory / 'calendar.json') != registration['CalendarSha256']
            or file_hash(Path(__file__)) != registration['ScriptSha256']
            or file_hash(Path(J.__file__)) != registration['JournalScriptSha256']):
        raise ValueError('Registered calendar or implementation changed; migrate explicitly')
    events = J.read_journal(directory)
    for event in events:
        for field in ('snapshotSha256', 'receiptSha256'):
            checksum = event['Payload'].get(field)
            if checksum and (not re.fullmatch('[0-9a-f]{64}', checksum)
                             or file_hash(directory / 'captures' / checksum) != checksum):
                raise ValueError('Retained event capture changed')
    return events


def capture(directory, snapshot_path, receipt_path, now):
    snapshot, receipt = load(snapshot_path), load(receipt_path)
    registration = load(Path(directory) / 'registration.json')
    if (receipt.get('snapshotSha256') != file_hash(snapshot_path)
            or receipt.get('calendarSha256') != registration['CalendarSha256']
            or receipt.get('status') != 'ReviewedNormalizedCapture' or not receipt.get('evidence')
            or snapshot.get('currency') != 'USD' or snapshot.get('priceConvention') != 'RawUnadjusted'
            or utc(snapshot['capturedAt']) > now):
        raise ValueError('Matching reviewed raw USD snapshot/calendar receipt required')
    calendar = {s['session']: s for s in load(Path(directory) / 'calendar.json')['sessions']}
    for bars in snapshot['series'].values():
        dates = [b['session'] for b in bars]
        if dates != sorted(set(dates)):
            raise ValueError('Duplicate or unordered captured sessions')
        for bar in bars:
            if (bar['session'] not in calendar or utc(bar['availableAt']) < utc(calendar[bar['session']]['closeAt'])
                    or utc(bar['availableAt']) > utc(snapshot['capturedAt'])):
                raise ValueError('Bar availability differs from calendar/capture time')
            prices = [bar[k] for k in ('open', 'high', 'low', 'close')]
            if (any(not finite(x, True) for x in prices) or bar['low'] > min(bar['open'], bar['close'])
                    or bar['high'] < max(bar['open'], bar['close'])
                    or not finite(bar['cash']) or bar['cash'] < 0 or not finite(bar['split'], True)):
                raise ValueError('Invalid raw OHLC, cash or split value')
    return snapshot


def retain(directory, *paths):
    result = []
    for path in paths:
        checksum = file_hash(path)
        target = Path(directory) / 'captures' / checksum
        if target.exists():
            if file_hash(target) != checksum:
                raise ValueError('Capture archive changed')
        else:
            with target.open('xb') as stream:
                stream.write(Path(path).read_bytes())
        result.append(checksum)
    return result


def supported(bar):
    if bar.get('action') not in ('None', 'Split'):
        return False
    if bar['split'] != 1 and (bar.get('action') != 'Split' or bar.get('actionVerified') is not True):
        return False
    return not (bar['split'] != 1 and bar['cash'] != 0)


def features(bars):
    if len(bars) < 253 or any(not supported(b) for b in bars):
        raise ValueError('Incomplete history or unsupported historical action')
    index = [0.]
    for previous, bar in zip(bars, bars[1:]):
        index.append(index[-1] + math.log((bar['close'] * bar['split'] + bar['cash']) / previous['close']))
    returns = [index[i] - index[i-1] for i in range(len(index)-20, len(index))]
    return [math.expm1(index[-1]-index[-21]), math.expm1(index[-1]-index[-61]),
            statistics.stdev(returns), math.expm1(index[-22]-index[-253])]


def cash_return(bars):
    # Purchase at the entry open: entry-day cash and split entitlement are excluded.
    if not bars or any(not supported(b) for b in bars):
        raise ValueError('UnsupportedAction')
    shares = 1. / bars[0]['open']
    for bar in bars[1:]:
        shares *= bar['split']
        shares *= 1 + bar['cash'] / bar['close']
    return shares * bars[-1]['close'] - 1


def record_forecast(directory, session, snapshot_path, receipt_path, now=None):
    now = now or datetime.now(timezone.utc)
    directory = Path(directory)
    with journal_lock(directory):
        events = read_journal(directory)
        registration = load(directory / 'registration.json')
        calendar = load(directory / 'calendar.json')['sessions']
        dates = [s['session'] for s in calendar]
        i = dates.index(session)
        policy = registration['Policy']
        decision = utc(calendar[i]['closeAt']) + timedelta(seconds=policy['decisionDelaySeconds'])
        if (i < 252 or i + 63 >= len(calendar) or dates[i+1][:7] == session[:7]
                or not utc(registration['RecordedAtUtc']) < decision <= now < utc(calendar[i+1]['openAt'])
                or (now-decision).total_seconds() > policy['maximumRecordingDelaySeconds']
                or any(e['Kind'] == 'RankingDecision' and e['Payload']['session'] == session for e in events)):
            raise ValueError('Fresh unique monthly decision after registration and before entry required')
        snapshot = capture(directory, snapshot_path, receipt_path, now)
        if registration['ClockMode'] == 'ActualUtc' and snapshot.get('reconstructionOnly') is True:
            raise ValueError('Historical reconstructions cannot enter an actual-clock registration')
        if utc(snapshot['capturedAt']) > decision:
            raise ValueError('Decision inputs must be captured by the fixed cutoff')
        if any(utc(b['availableAt']) > decision for bars in snapshot['series'].values() for b in bars):
            raise ValueError('A forecast snapshot cannot contain data available after its decision')
        model = load(directory / 'modelset.json')['models']['RidgeTechnical']
        members, audit = [], []
        for issuer in policy['issuers']:
            symbol = issuer['symbol']
            bars = snapshot['series'].get(symbol, [])
            window = [b for b in bars if dates[i-252] <= b['session'] <= session]
            reason = None
            if [b['session'] for b in window] != dates[i-252:i+1]:
                reason = 'MissingDecisionHistory'
            elif any(not supported(b) for b in window):
                reason = 'UnsupportedPastAction'
            audit.append({**issuer, 'eligible': reason is None, 'reason': reason})
            if reason:
                continue
            x = features(window)
            score = model['intercept'] + math.fsum((v-a)/b*c for v, a, b, c in zip(x, model['mean'], model['scale'], model['coefficients']))
            if not finite(score):
                raise ValueError('Nonfinite model output')
            members.append({**issuer, 'features': x, 'Momentum': x[-1], 'RidgeTechnical': score,
                            'knownBarsSha256': identity(bars)})
        ready = len(members) >= policy['minimumNames'] and len({r['sector'] for r in members}) >= policy['minimumSectors']
        snapshot_hash, receipt_hash = retain(directory, snapshot_path, receipt_path)
        payload = {'session': session, 'decisionAt': decision.isoformat(), 'entrySession': dates[i+1], 'maturitySession': dates[i+63],
                   'status': 'ForecastRecorded' if ready else 'BlockedSupport', 'audit': audit, 'members': members if ready else [],
                   'snapshotSha256': snapshot_hash, 'receiptSha256': receipt_hash}
        append_event(directory, events, 'RankingDecision', payload, now)
        return events[-1]


def record_outcomes(directory, snapshot_path, receipt_path, now=None):
    now = now or datetime.now(timezone.utc)
    directory = Path(directory)
    with journal_lock(directory):
        events = read_journal(directory)
        snapshot = capture(directory, snapshot_path, receipt_path, now)
        calendar = load(directory / 'calendar.json')['sessions']
        dates = [s['session'] for s in calendar]
        completed = {e['Payload']['forecastSequence'] for e in events if e['Kind'] == 'RankingOutcome'}
        pending = [e for e in events if e['Kind'] == 'RankingDecision' and e['Payload']['status'] == 'ForecastRecorded' and e['Sequence'] not in completed]
        count = 0
        for event in pending:
            forecast = event['Payload']
            end = dates.index(forecast['maturitySession'])
            if utc(calendar[end]['closeAt']) > now:
                continue
            start = dates.index(forecast['entrySession'])
            results, incidents = [], []
            for member in forecast['members']:
                symbol = member['symbol']
                bars = snapshot['series'].get(symbol, [])
                known = [b for b in bars if b['session'] <= forecast['session']]
                window = [b for b in bars if forecast['entrySession'] <= b['session'] <= forecast['maturitySession']]
                reason = None
                if not bars:
                    reason = 'MissingMember'
                elif identity(known) != member['knownBarsSha256']:
                    reason = 'KnownInputRevision'
                elif [b['session'] for b in window] != dates[start:end+1]:
                    reason = 'MissingOutcomeSession'
                elif any(utc(b['availableAt']) > now for b in window):
                    reason = 'OutcomeNotAvailable'
                elif any(not supported(b) for b in window):
                    reason = 'UnsupportedAction'
                gross = None if reason else cash_return(window)
                if reason:
                    incidents.append({'symbol': symbol, 'reason': reason})
                results.append({'symbol': symbol, 'grossReturn': gross, 'relativeReturn': None})
            benchmark = None if incidents else math.fsum(r['grossReturn'] for r in results) / len(results)
            if benchmark is not None:
                for row in results:
                    row['relativeReturn'] = row['grossReturn'] - benchmark
            snapshot_hash, receipt_hash = retain(directory, snapshot_path, receipt_path)
            append_event(directory, events, 'RankingOutcome', {'forecastSequence': event['Sequence'],
                         'status': 'Unresolved' if incidents else 'Complete', 'members': results,
                         'benchmarkReturn': benchmark, 'incidents': incidents, 'maturitySession': forecast['maturitySession'],
                         'snapshotSha256': snapshot_hash, 'receiptSha256': receipt_hash}, now)
            count += 1
        return count


def rank_ic(a, b):
    def ranks(values):
        return [(sum(v < x for v in values) + (sum(v == x for v in values)+1)/2) for x in values]
    a, b = ranks(a), ranks(b)
    if len(set(a)) < 2 or len(set(b)) < 2:
        return None
    return statistics.correlation(a, b)


def report(directory):
    events = read_journal(directory)
    forecasts = {e['Sequence']: e['Payload'] for e in events if e['Kind'] == 'RankingDecision' and e['Payload']['status'] == 'ForecastRecorded'}
    outcomes = [e['Payload'] for e in events if e['Kind'] == 'RankingOutcome']
    metrics = []
    for outcome in outcomes:
        if outcome['status'] != 'Complete':
            continue
        forecast = forecasts[outcome['forecastSequence']]
        targets = [r['relativeReturn'] for r in outcome['members']]
        metrics.append({'session': forecast['session'], 'members': len(targets),
                        'rankIc': {name: rank_ic([r[name] for r in forecast['members']], targets) for name in ('Momentum', 'RidgeTechnical')},
                        'ridgeMse': statistics.mean((r['RidgeTechnical']-y)**2 for r, y in zip(forecast['members'], targets)),
                        'zeroMse': statistics.mean(y*y for y in targets)})
    return {'clockMode': load(Path(directory) / 'registration.json')['ClockMode'], 'forecastCohorts': len(forecasts), 'blockedDecisions': sum(e['Kind'] == 'RankingDecision' and e['Payload']['status'] == 'BlockedSupport' for e in events),
            'pendingCohorts': len(forecasts)-len(outcomes), 'completeCohorts': len(metrics),
            'unresolvedCohorts': sum(r['status'] == 'Unresolved' for r in outcomes), 'metrics': metrics,
            'predictiveGatePassed': False, 'promotionAllowed': False, 'strategyPnl': False,
            'interpretation': 'Descriptive operational monitoring; overlapping 63-session cohorts, unresolved cohorts retained; no confirmatory inference'}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    registration = commands.add_parser('register')
    for name in ('policy', 'models', 'calendar', 'output'):
        registration.add_argument('--'+name, type=Path, required=True)
    registration.add_argument('--source-commit', required=True)
    for name in ('record-forecast', 'record-outcomes', 'report'):
        command = commands.add_parser(name)
        command.add_argument('--registration', type=Path, required=True)
        if name != 'report':
            command.add_argument('--snapshot', type=Path, required=True)
            command.add_argument('--receipt', type=Path, required=True)
        if name == 'record-forecast':
            command.add_argument('--session', required=True)
    args = parser.parse_args()
    if args.command == 'register':
        result = register(args.policy, args.models, args.calendar, args.output, args.source_commit)
    elif args.command == 'record-forecast':
        result = record_forecast(args.registration, args.session, args.snapshot, args.receipt)
    elif args.command == 'record-outcomes':
        result = {'appended': record_outcomes(args.registration, args.snapshot, args.receipt)}
    else:
        result = report(args.registration)
    print(json.dumps(result, indent=2, allow_nan=False))


if __name__ == '__main__':
    main()
