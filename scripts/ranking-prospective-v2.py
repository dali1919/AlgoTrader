#!/usr/bin/env python3
"""Versioned append-only ranking settlement with bounded data-recovery attempts.

The original v1 implementation and its historical journals remain unchanged.
"""
import argparse
import importlib.util
import json
import math
import re
import statistics
from datetime import datetime, timedelta, timezone
from pathlib import Path

SPEC = importlib.util.spec_from_file_location('ranking_legacy_core', Path(__file__).with_name('ranking-prospective.py'))
CORE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(CORE)
J = CORE.J
load, file_hash, identity, utc = CORE.load, CORE.file_hash, CORE.identity, CORE.utc
write, finite, calendar_sessions = CORE.write, CORE.finite, CORE.calendar_sessions
journal_lock, append_event = CORE.journal_lock, CORE.append_event
capture, retain = CORE.capture, CORE.retain
supported, features, cash_return, rank_ic = CORE.supported, CORE.features, CORE.cash_return, CORE.rank_ic
FEATURES = CORE.FEATURES
REVIEW_REASONS = {'KnownInputRevision', 'UnsupportedAction'}


def register(policy_path, models_path, calendar_path, output, source_commit, now=None):
    simulated = now is not None
    now = now or datetime.now(timezone.utc)
    policy, bundle, calendar = load(policy_path), load(models_path), load(calendar_path)
    if (policy.get('version') != 'prospective-ranking-63-v2' or policy.get('horizonSessions') != 63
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
    grace = policy.get('settlement', {}).get('dataGraceCalendarDays')
    if not isinstance(grace, int) or isinstance(grace, bool) or not 1 <= grace <= 30:
        raise ValueError('A fixed one-to-thirty calendar-day grace period is required')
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
                    'LegacyCoreSha256': file_hash(Path(CORE.__file__)),
                    'ScriptSha256': file_hash(Path(__file__)), 'JournalScriptSha256': file_hash(Path(J.__file__)),
                    'PredictiveValidation': 'NotEstablished', 'ScientificGatePassed': False,
                    'Status': 'OperationalResearchRegistration', 'NoAutomaticTrading': True,
                    'ClockMode': 'SimulatedClockRehearsal' if simulated else 'ActualUtc'}
    write(output / 'registration.json', registration)
    return registration


def read_journal(directory):
    directory = Path(directory)
    registration = load(directory / 'registration.json')
    if registration['Policy'].get('version') != 'prospective-ranking-63-v2':
        raise ValueError('Use the unchanged v1 reader for legacy journals')
    if (file_hash(Path(CORE.__file__)) != registration['LegacyCoreSha256']
            or file_hash(directory / 'calendar.json') != registration['CalendarSha256']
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
        registration = load(directory/'registration.json')
        snapshot = capture(directory, snapshot_path, receipt_path, now)
        calendar = load(directory/'calendar.json')['sessions']
        dates = [s['session'] for s in calendar]
        finalized = {e['Payload']['forecastSequence'] for e in events if e['Kind'] == 'RankingOutcome'}
        attempts = [e for e in events if e['Kind'] == 'RankingSettlementAttempt']
        pending = [e for e in events if e['Kind'] == 'RankingDecision'
                   and e['Payload']['status'] == 'ForecastRecorded' and e['Sequence'] not in finalized]
        appended = 0
        for event in pending:
            forecast = event['Payload']
            end = dates.index(forecast['maturitySession'])
            maturity = utc(calendar[end]['closeAt'])
            if maturity > now:
                continue
            deadline = maturity + timedelta(days=registration['Policy']['settlement']['dataGraceCalendarDays'])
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
                elif any(utc(b['availableAt']) > deadline for b in window):
                    reason = 'OutcomeAfterDeadline'
                elif any(not supported(b) for b in window):
                    reason = 'UnsupportedAction'
                gross = None if reason else cash_return(window)
                if reason:
                    incidents.append({'symbol': symbol, 'reason': reason})
                results.append({'symbol': symbol, 'grossReturn': gross, 'relativeReturn': None})
            # A previously observed economic revision/action needs a separate review;
            # disappearance of that evidence in a later capture is not approval.
            for attempt in attempts:
                if attempt['Payload']['forecastSequence'] != event['Sequence']:
                    continue
                for incident in attempt['Payload']['incidents']:
                    if incident['reason'] in REVIEW_REASONS and incident not in incidents:
                        incidents.append(incident)
            benchmark = None if incidents else math.fsum(r['grossReturn'] for r in results)/len(results)
            if benchmark is not None:
                for row in results:
                    row['relativeReturn'] = row['grossReturn']-benchmark
            snapshot_hash, receipt_hash = retain(directory, snapshot_path, receipt_path)
            complete = not incidents
            terminal = complete or now >= deadline
            status = ('Complete' if complete else 'Unresolved') if terminal else (
                'PendingReview' if any(i['reason'] in REVIEW_REASONS for i in incidents) else 'PendingData')
            payload = {'forecastSequence': event['Sequence'], 'status': status, 'members': results,
                       'benchmarkReturn': benchmark, 'incidents': incidents, 'maturitySession': forecast['maturitySession'],
                       'settlementDeadlineAtUtc': deadline.isoformat(), 'snapshotSha256': snapshot_hash,
                       'receiptSha256': receipt_hash, 'policyVersion': registration['Policy']['version']}
            if not terminal:
                fingerprint = identity(payload)
                if any(e['Payload'].get('attemptFingerprint') == fingerprint for e in attempts):
                    continue
                payload['attemptFingerprint'] = fingerprint
            append_event(directory, events, 'RankingOutcome' if terminal else 'RankingSettlementAttempt', payload, now)
            if not terminal:
                attempts.append(events[-1])
            appended += 1
        return appended


def report(directory):
    events = read_journal(directory)
    forecasts = {e['Sequence']: e['Payload'] for e in events if e['Kind'] == 'RankingDecision' and e['Payload']['status'] == 'ForecastRecorded'}
    outcomes = [e['Payload'] for e in events if e['Kind'] == 'RankingOutcome']
    settled = {e['forecastSequence'] for e in outcomes}
    attempts = [e['Payload'] for e in events if e['Kind'] == 'RankingSettlementAttempt']
    last_attempts = {e['forecastSequence']: e for e in attempts if e['forecastSequence'] not in settled}
    metrics = []
    for outcome in outcomes:
        if outcome['status'] != 'Complete':
            continue
        forecast = forecasts[outcome['forecastSequence']]
        target = [r['relativeReturn'] for r in outcome['members']]
        metrics.append({'session': forecast['session'], 'members': len(target),
                        'rankIc': {m: rank_ic([r[m] for r in forecast['members']], target) for m in ('Momentum','RidgeTechnical')},
                        'ridgeMse': statistics.mean((r['RidgeTechnical']-y)**2 for r,y in zip(forecast['members'],target)),
                        'zeroMse': statistics.mean(y*y for y in target)})
    return {'clockMode': load(Path(directory)/'registration.json')['ClockMode'],
            'policyVersion': 'prospective-ranking-63-v2', 'forecastCohorts': len(forecasts),
            'blockedDecisions': sum(e['Kind']=='RankingDecision' and e['Payload']['status']=='BlockedSupport' for e in events),
            'pendingCohorts': len(forecasts)-len(outcomes), 'completeCohorts': len(metrics),
            'unresolvedCohorts': sum(e['status']=='Unresolved' for e in outcomes),
            'pendingDataCohorts': sum(e['status']=='PendingData' for e in last_attempts.values()),
            'pendingReviewCohorts': sum(e['status']=='PendingReview' for e in last_attempts.values()),
            'settlementAttempts': len(attempts), 'openSettlementIncidents': list(last_attempts.values()),
            'metrics': metrics, 'predictiveGatePassed': False, 'promotionAllowed': False, 'strategyPnl': False}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    registration = commands.add_parser('register')
    for name in ('policy','models','calendar','output'):
        registration.add_argument('--'+name,type=Path,required=True)
    registration.add_argument('--source-commit',required=True)
    for name in ('record-forecast','record-outcomes','report'):
        command = commands.add_parser(name)
        command.add_argument('--registration',type=Path,required=True)
        if name != 'report':
            command.add_argument('--snapshot',type=Path,required=True)
            command.add_argument('--receipt',type=Path,required=True)
        if name == 'record-forecast':
            command.add_argument('--session',required=True)
    args = parser.parse_args()
    if args.command == 'register':
        result = register(args.policy,args.models,args.calendar,args.output,args.source_commit)
    elif args.command == 'record-forecast':
        result = record_forecast(args.registration,args.session,args.snapshot,args.receipt)
    elif args.command == 'record-outcomes':
        result = {'appended': record_outcomes(args.registration,args.snapshot,args.receipt)}
    else:
        result = report(args.registration)
    print(json.dumps(result,indent=2,allow_nan=False))


if __name__ == '__main__':
    main()
