#!/usr/bin/env python3
"""Collect, replay-check and connect real provider captures to the ranking journal."""
import argparse
import copy
import importlib.util
import json
import os
import time
import uuid
from datetime import date, datetime, timedelta, timezone
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
from urllib.request import Request, build_opener, HTTPRedirectHandler
from zoneinfo import ZoneInfo

SPEC = importlib.util.spec_from_file_location('ranking_journal', Path(__file__).with_name('ranking-prospective-v2.py'))
R = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(R)
ROOT = Path(__file__).resolve().parents[1]
ENDPOINTS = {'prices': 'https://api.twelvedata.com/time_series',
             'reference': 'https://data.alpaca.markets/v2/stocks/bars',
             'actions': 'https://data.alpaca.markets/v1/corporate-actions'}
REQUIRED_KEYS = ('TWELVEDATA_API_KEY', 'ALPACA_API_KEY_ID', 'ALPACA_API_SECRET_KEY')


class FeedError(ValueError):
    pass


class NoRedirects(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


class ProviderClient:
    def __init__(self, account_environment, environment=None):
        env = os.environ if environment is None else environment
        missing = [key for key in REQUIRED_KEYS if not env.get(key)]
        if missing:
            raise FeedError('MissingCredentials: ' + ', '.join(missing))
        if account_environment not in ('paper', 'live'):
            raise FeedError('InvalidAccountEnvironment')
        self.keys = {key: env[key] for key in REQUIRED_KEYS}
        self.calendar_url = ('https://paper-api.alpaca.markets' if account_environment == 'paper'
                             else 'https://api.alpaca.markets') + '/v2/calendar'
        self.opener = build_opener(NoRedirects())
        self.reservations = []
        self.requests = 0

    def request(self, kind, query):
        url = self.calendar_url if kind == 'calendar' else ENDPOINTS[kind]
        for attempt in range(3):
            self.requests += 1
            if self.requests > 80:
                raise FeedError('RequestBudgetExceeded')
            if kind == 'prices':
                while True:
                    now = time.monotonic()
                    self.reservations = [t for t in self.reservations if now-t < 61]
                    if len(self.reservations) < 8:
                        self.reservations.append(now)
                        break
                    time.sleep(min(55, max(.01, 61-(now-self.reservations[0]))))
            params = dict(query)
            headers = {'Accept': 'application/json', 'User-Agent': 'AlgoTrader-Ranking-Research/1'}
            if kind == 'prices':
                params['apikey'] = self.keys['TWELVEDATA_API_KEY']
            else:
                headers.update({'APCA-API-KEY-ID': self.keys['ALPACA_API_KEY_ID'],
                                'APCA-API-SECRET-KEY': self.keys['ALPACA_API_SECRET_KEY']})
            try:
                request = Request(url+'?'+urlencode(params), headers=headers)
                with self.opener.open(request, timeout=30) as response:
                    body = response.read(16*1024*1024+1)
                if len(body) > 16*1024*1024:
                    raise FeedError('ResponseTooLarge')
                if any(secret.encode() in body for secret in self.keys.values()):
                    raise FeedError('ProviderBodyContainsCredential')
                return body, datetime.now(timezone.utc)
            except HTTPError as error:
                # Do not propagate URLs, request headers, or provider bodies containing keys.
                if (error.code == 429 or error.code >= 500) and attempt < 2:
                    time.sleep(min(30, 2**attempt))
                    continue
                raise FeedError('ProviderHttpStatus:' + str(error.code)) from None
            except (URLError, TimeoutError, OSError):
                if attempt < 2:
                    time.sleep(2**attempt)
                    continue
                raise FeedError('ProviderTransportFailure') from None
        raise FeedError('ProviderRetryLimit')


def number(value, positive=False):
    if isinstance(value, bool):
        raise FeedError('InvalidNumericValue')
    try:
        result = float(value)
    except (TypeError, ValueError):
        raise FeedError('InvalidNumericValue') from None
    if not R.finite(result, positive):
        raise FeedError('InvalidNumericValue')
    return result


def normalize_calendar(rows):
    if not isinstance(rows, list) or not rows:
        raise FeedError('MissingProviderCalendar')
    sessions = []
    for row in rows:
        day = date.fromisoformat(row['date'])
        def timestamp(field):
            local = datetime.fromisoformat(day.isoformat()+'T'+row[field]).replace(tzinfo=ZoneInfo('America/New_York'))
            return local.astimezone(timezone.utc).isoformat()
        sessions.append({'session': day.isoformat(), 'openAt': timestamp('open'), 'closeAt': timestamp('close')})
    result = {'sessions': sessions, 'evidence': 'Alpaca trading calendar capture; exchange holidays and early-close times supplied by provider'}
    R.calendar_sessions(result)
    return result


def safe_file(directory, name):
    if not isinstance(name, str) or Path(name).is_absolute() or '..' in Path(name).parts:
        raise FeedError('UnsafeCapturePath')
    path = (directory/name).resolve()
    if not path.is_relative_to(directory.resolve()):
        raise FeedError('UnsafeCapturePath')
    return path


def body(directory, record):
    path = safe_file(directory, record['path'])
    if R.file_hash(path) != record['sha256']:
        raise FeedError('RawSourceHashMismatch')
    return R.load(path)


def normalize(directory, manifest, policy, previous=None):
    records = manifest['records']
    groups = {kind: [r for r in records if r['kind'] == kind] for kind in ('calendar', 'actions', 'reference', 'prices')}
    if len(groups['calendar']) != 1 or not groups['actions'] or not groups['reference']:
        raise FeedError('IncompleteGlobalSources')
    if any(r['kind'] not in groups for r in records):
        raise FeedError('UnknownCaptureKind')
    times = [R.utc(r['receivedAt']) for r in records]
    if times != sorted(times):
        raise FeedError('CaptureClockMovedBackwards')
    for kind in ('actions', 'reference'):
        previous_token = None
        seen_tokens = set()
        for record in groups[kind]:
            if record['query'].get('page_token') != previous_token:
                raise FeedError('BrokenPageChain')
            token = body(directory, record).get('next_page_token')
            if token and (not isinstance(token, str) or token in seen_tokens):
                raise FeedError('RepeatedPageToken')
            if token:
                seen_tokens.add(token)
            previous_token = token
        if previous_token:
            raise FeedError('UnfinishedPageChain')
    for record in records:
        if R.utc(record['receivedAt']) > R.utc(manifest['capturedAt']):
            raise FeedError('CaptureTimeMismatch')
    calendar = normalize_calendar(body(directory, groups['calendar'][0]))
    sessions = calendar['sessions']
    closed = [s for s in sessions if R.utc(s['closeAt']) <= R.utc(manifest['capturedAt'])]
    if not closed:
        raise FeedError('NoCompletedSession')
    expected = [s['session'] for s in closed]
    symbols = [r['symbol'] for r in policy['issuers']]
    if groups['calendar'][0]['query'] != {'start': manifest['config']['calendarStart'], 'end': manifest['config']['calendarEnd']}:
        raise FeedError('CalendarRequestChanged')
    for record in groups['reference']:
        query = record['query']
        if (query.get('feed') != 'sip' or query.get('adjustment') != 'raw' or query.get('asof') != '-'
                or query.get('currency') != 'USD' or query.get('timeframe') != '1Day'
                or query.get('symbols') != ','.join(symbols) or query.get('start') != expected[0]+'T00:00:00Z'
                or query.get('end') != expected[-1]+'T23:59:59Z'):
            raise FeedError('ReferenceRequestChanged')
    for record in groups['actions']:
        query = record['query']
        if query.get('symbols') != ','.join(symbols) or query.get('data_quality') != 'all' or 'types' in query or query.get('start') != '1970-01-01' or query.get('end') != manifest['config']['calendarEnd']:
            raise FeedError('ActionCoverageRequestChanged')
    for record in groups['prices']:
        query = record['query']
        if (query.get('adjust') != 'none' or query.get('interval') != '1day'
                or query.get('start_date') != expected[0]+'T00:00:00'
                or query.get('end_date') != expected[-1]+'T23:59:59'):
            raise FeedError('PrimaryRequestChanged')
    action_map = {s: {} for s in symbols}
    informational_actions = []
    seen = set()
    for record in groups['actions']:
        document = body(directory, record)
        if not isinstance(document.get('corporate_actions'), dict):
            raise FeedError('CorporateActionEntitlementOrSchemaBlocked')
        for kind, events in document['corporate_actions'].items():
            if not isinstance(events, list):
                raise FeedError('CorporateActionSchemaBlocked')
            for event in events:
                event_id = event.get('id')
                if not event_id or event_id in seen:
                    raise FeedError('DuplicateOrUnidentifiedAction')
                seen.add(event_id)
                affected = {v for k, v in event.items() if k in ('symbol', 'source_symbol', 'old_symbol', 'new_symbol', 'acquiree_symbol', 'acquirer_symbol') and v in symbols}
                if not affected:
                    raise FeedError('UnmappedCorporateAction')
                acquirer_context = set()
                if kind in ('cash_mergers', 'stock_mergers', 'stock_and_cash_mergers'):
                    acquiree, acquirer = event.get('acquiree_symbol'), event.get('acquirer_symbol')
                    if (not isinstance(acquiree, str) or not acquiree.strip()
                            or acquirer is not None and (not isinstance(acquirer, str) or not acquirer.strip())
                            or acquiree == acquirer
                            or kind != 'cash_mergers' and acquirer is None):
                        raise FeedError('IncompleteOrAmbiguousMergerRoles')
                    # Merger consideration belongs to acquired shares, not existing buyer shares.
                    # Retain buyer context without inventing a conversion or cash entitlement.
                    acquirer_context = {acquirer} & set(symbols)
                    affected = {acquiree} & set(symbols)
                ex_date = event.get('ex_date') or event.get('effective_date')
                if kind in ('name_changes', 'worthless_removals'):
                    ex_date = ex_date or event.get('process_date')
                if not ex_date:
                    # An incomplete event cannot be silently interpreted as no action.
                    raise FeedError('IncompleteCorporateAction')
                date.fromisoformat(ex_date)
                if ex_date not in expected:
                    if expected[0] <= ex_date <= expected[-1]:
                        raise FeedError('ActionOnMissingExchangeSession')
                    continue
                if acquirer_context:
                    informational_actions.append({'id': event_id, 'type': kind, 'session': ex_date,
                                                  'symbols': sorted(acquirer_context),
                                                  'reason': 'AcquirerHasNoHolderConversion'})
                for symbol in affected:
                    if ex_date in action_map[symbol]:
                        raise FeedError('MultipleSameSessionActionsRequireReview')
                    if kind == 'cash_dividends':
                        rate = number(event.get('rate'))
                        if rate < 0 or event.get('currency', 'USD') != 'USD' or event.get('due_bill_on_date') or event.get('due_bill_off_date'):
                            raise FeedError('UnsupportedCashEntitlement')
                        action_map[symbol][ex_date] = {'cash': rate, 'split': 1., 'action': 'None'}
                    elif kind in ('forward_splits', 'reverse_splits'):
                        ratio = number(event.get('new_rate'), True)/number(event.get('old_rate'), True)
                        action_map[symbol][ex_date] = {'cash': 0., 'split': ratio, 'action': 'Split', 'actionVerified': False}
                    else:
                        action_map[symbol][ex_date] = {'cash': 0., 'split': 1., 'action': kind}
    reference = {s: {} for s in symbols}
    for record in groups['reference']:
        document = body(directory, record)
        if not isinstance(document.get('bars'), dict):
            raise FeedError('ReferenceEntitlementOrSchemaBlocked')
        for symbol, bars in document['bars'].items():
            if symbol not in reference:
                raise FeedError('UnexpectedReferenceSymbol')
            for row in bars:
                session = R.utc(row['t']).astimezone(ZoneInfo('America/New_York')).date().isoformat()
                if session in reference[symbol]:
                    raise FeedError('DuplicateReferenceSession')
                reference[symbol][session] = {k: number(row[v], True) for k, v in zip(('open','high','low','close'), ('o','h','l','c'))}
    primary = {r['query']['symbol']: r for r in groups['prices']}
    if len(primary) != len(groups['prices']) or set(primary)-set(symbols):
        raise FeedError('DuplicatePrimarySource')
    series, issues = {}, []
    old_series = (previous or {}).get('series', {})
    if any(R.utc(b['availableAt']) > R.utc(manifest['capturedAt']) for bars in old_series.values() for b in bars):
        raise FeedError('CaptureClockMovedBackwards')
    for symbol in symbols:
        disagreements = []
        try:
            if symbol not in primary:
                raise FeedError('PrimaryCaptureUnavailable')
            record = primary[symbol]
            document = body(directory, record)
            meta = document.get('meta', {})
            if (meta.get('symbol') != symbol or meta.get('currency') != 'USD' or meta.get('interval') != '1day'
                    or meta.get('exchange_timezone') != 'America/New_York' or not isinstance(document.get('values'), list)):
                raise FeedError('PrimaryIdentityOrSchemaBlocked')
            rows = {}
            for row in document['values']:
                session = row['datetime']
                if session in rows or session not in expected:
                    raise FeedError('DuplicateOrUnexpectedPrimarySession')
                rows[session] = {k: number(row[k], True) for k in ('open','high','low','close')}
            if sorted(rows) != expected or sorted(reference[symbol]) != expected:
                raise FeedError('IncompletePriceCalendar')
            normalized = []
            old = {b['session']: b for b in old_series.get(symbol, [])}
            for session in expected:
                prices = rows[session]
                if prices['low'] > min(prices['open'], prices['close']) or prices['high'] < max(prices['open'], prices['close']):
                    raise FeedError('InvalidOhlc')
                for field, primary_price in prices.items():
                    reference_price = reference[symbol][session][field]
                    difference = abs(primary_price-reference_price)
                    tolerance = .01+.0001*abs(primary_price)
                    if difference > tolerance:
                        disagreements.append({'session': session, 'field': field, 'primary': primary_price,
                                              'reference': reference_price, 'absoluteDifference': difference,
                                              'tolerance': tolerance})
                economic = {'session': session, **prices, **action_map[symbol].get(session, {'cash': 0., 'split': 1., 'action': 'None'})}
                old_bar = old.get(session)
                first_seen = manifest['capturedAt']
                if old_bar and {k:v for k,v in old_bar.items() if k != 'availableAt'} == economic:
                    first_seen = old_bar['availableAt']
                normalized.append({**economic, 'availableAt': first_seen})
            if disagreements:
                raise FeedError('RawOhlcDisagreement')
            series[symbol] = normalized
        except FeedError as error:
            issue = {'symbol': symbol, 'reason': str(error)}
            if disagreements:
                issue['disagreements'] = disagreements
            issues.append(issue)
    snapshot = {'currency': 'USD', 'priceConvention': 'RawUnadjusted', 'capturedAt': manifest['capturedAt'], 'series': series,
                'clockMode': manifest['clockMode']}
    evidence = {'qualification': 'ConditionalTwoProviderRawOhlcAndSingleProviderActions',
                'issuerIssues': issues, 'informationalActions': informational_actions,
                'calendarProvider': 'Alpaca', 'primary': 'TwelveData adjust=none',
                'reference': 'Alpaca SIP adjustment=raw', 'actions': 'Alpaca all types, data_quality=all',
                'limitations': 'No guarantee against vendor-omitted or delayed actions; unverified splits stay unsupported'}
    return calendar, snapshot, evidence


def collect(policy_path, config, output, client=None, previous=None):
    client = client or ProviderClient(config['environment'])
    output = Path(output)
    output.mkdir(parents=True, exist_ok=False)
    (output/'raw').mkdir()
    policy = R.load(policy_path)
    R.write(output/'policy.json', policy)
    manifest = {'version': 'ranking-live-feed-v3', 'records': [], 'errors': [],
                'config': config, 'policySha256': R.file_hash(output/'policy.json'),
                'clockMode': 'ActualUtc' if isinstance(client, ProviderClient) else 'InjectedTransportRehearsal',
                'scriptSha256': R.file_hash(Path(__file__))}
    def request(kind, query):
        raw, received = client.request(kind, query)
        path = 'raw/'+str(len(manifest['records'])).zfill(4)+'.json'
        (output/path).write_bytes(raw)
        record = {'kind': kind, 'query': query, 'path': path, 'sha256': R.file_hash(output/path), 'receivedAt': received.isoformat()}
        manifest['records'].append(record)
        return json.loads(raw)
    def pages(kind, query, field):
        tokens = set()
        for _ in range(32):
            document = request(kind, query)
            if not isinstance(document.get(field), dict):
                raise FeedError('GlobalProviderEntitlementOrSchemaBlocked')
            token = document.get('next_page_token')
            if not token:
                return
            if not isinstance(token, str) or token in tokens:
                raise FeedError('RepeatedPaginationToken')
            tokens.add(token)
            query = {**query, 'page_token': token}
        raise FeedError('PageBudgetExceeded')
    try:
        calendar = normalize_calendar(request('calendar', {'start': config['calendarStart'], 'end': config['calendarEnd']}))
        observed = max(R.utc(r['receivedAt']) for r in manifest['records'])
        closed = [s for s in calendar['sessions'] if R.utc(s['closeAt']) <= observed]
        if not closed:
            raise FeedError('NoCompletedSession')
        start, end = closed[0]['session'], closed[-1]['session']
        symbols = ','.join(r['symbol'] for r in policy['issuers'])
        # Query process dates without a lower bound near the feature window: later
        # processing and earlier declarations must not be confused with ex dates.
        pages('actions', {'symbols': symbols, 'start': '1970-01-01', 'end': config['calendarEnd'],
                          'data_quality': 'all', 'limit': 1000, 'sort': 'asc'}, 'corporate_actions')
        pages('reference', {'symbols': symbols, 'start': start+'T00:00:00Z', 'end': end+'T23:59:59Z',
                            'timeframe': '1Day', 'limit': 10000, 'feed': 'sip', 'adjustment': 'raw',
                            'asof': '-', 'currency': 'USD', 'sort': 'asc'}, 'bars')
        for symbol in symbols.split(','):
            try:
                # A date-only upper bound excludes that day's daily bar at Twelve Data.
                # Daily bounds use the exchange's local time; retain exact queries for replay.
                request('prices', {'symbol': symbol, 'interval': '1day', 'start_date': start+'T00:00:00',
                                   'end_date': end+'T23:59:59', 'outputsize': 5000, 'adjust': 'none', 'format': 'JSON'})
            except FeedError as error:
                manifest['errors'].append({'symbol': symbol, 'reason': str(error)})
        manifest['capturedAt'] = max(R.utc(r['receivedAt']) for r in manifest['records']).isoformat()
        old = None
        if previous:
            verify(previous)
            old = {'series': R.load(Path(previous)/'known-series.json')}
            R.write(output/'previous-known-series.json', old)
            manifest['previousKnownSeriesSha256'] = R.file_hash(output/'previous-known-series.json')
        calendar, snapshot, evidence = normalize(output, manifest, policy, old)
        # A missing issuer stays missing in this capture. Its last accepted bars
        # survive separately and supply timestamps only if fresh economics match.
        known = {**((old or {}).get('series', {})), **snapshot['series']}
        R.write(output/'known-series.json', known)
        manifest['knownSeriesSha256'] = R.file_hash(output/'known-series.json')
        R.write(output/'manifest.json', manifest)
        R.write(output/'calendar.json', calendar)
        R.write(output/'snapshot.json', snapshot)
        receipt = {'snapshotSha256': R.file_hash(output/'snapshot.json'), 'calendarSha256': R.file_hash(output/'calendar.json'),
                   'status': 'ReviewedNormalizedCapture', 'sourceManifestSha256': R.file_hash(output/'manifest.json'), 'evidence': evidence}
        R.write(output/'receipt.json', receipt)
        verify(output)
        return {'status': 'CapturedAndChecked', 'qualifiedIssuerCount': len(snapshot['series']), 'issuerIssues': evidence['issuerIssues'], 'clockMode': manifest['clockMode']}
    except Exception as error:
        # Keep raw evidence even if no usable receipt can be issued. Never serialize
        # arbitrary transport exceptions: their message may contain credentials.
        R.write(output/'failure.json', {'status': 'Blocked', 'reason': str(error) if isinstance(error, FeedError) else type(error).__name__,
                                       'records': manifest['records'], 'issuerErrors': manifest['errors']})
        raise


def verify(directory):
    directory = Path(directory)
    try:
        manifest, receipt = R.load(directory/'manifest.json'), R.load(directory/'receipt.json')
        if (manifest.get('version') != 'ranking-live-feed-v3' or manifest['scriptSha256'] != R.file_hash(Path(__file__)) or R.file_hash(directory/'manifest.json') != receipt['sourceManifestSha256']
                or R.file_hash(directory/'policy.json') != manifest['policySha256']):
            raise FeedError('CaptureBindingMismatch')
        previous = None
        if manifest.get('previousKnownSeriesSha256'):
            if R.file_hash(directory/'previous-known-series.json') != manifest['previousKnownSeriesSha256']:
                raise FeedError('PreviousKnownSeriesChanged')
            previous = R.load(directory/'previous-known-series.json')
        calendar, snapshot, evidence = normalize(directory, manifest, R.load(directory/'policy.json'), previous)
        known = {**((previous or {}).get('series', {})), **snapshot['series']}
        if (R.file_hash(directory/'known-series.json') != manifest['knownSeriesSha256']
                or known != R.load(directory/'known-series.json')
                or calendar != R.load(directory/'calendar.json') or snapshot != R.load(directory/'snapshot.json')
                or R.file_hash(directory/'snapshot.json') != receipt['snapshotSha256']
                or R.file_hash(directory/'calendar.json') != receipt['calendarSha256']
                or receipt['status'] != 'ReviewedNormalizedCapture' or evidence != receipt['evidence']):
            raise FeedError('DerivedCaptureReplayMismatch')
        return snapshot, receipt
    except (KeyError, TypeError, OSError, ValueError) as error:
        if isinstance(error, FeedError):
            raise
        raise FeedError('MalformedOrMissingCaptureEvidence') from None


def installation(root):
    root = Path(root)
    config = R.load(root/'installation.json')
    if (config['scriptSha256'] != R.file_hash(Path(__file__)) or config['policySha256'] != R.file_hash(root/'policy.json')
            or config['calendarSha256'] != R.file_hash(root/'journal/calendar.json')):
        raise FeedError('InstallationBindingChanged')
    R.read_journal(root/'journal')
    return config


def initialize(root, policy_path, config, source_commit, client=None, now=None):
    root = Path(root)
    client = client or ProviderClient(config['environment'])
    if not isinstance(client, ProviderClient) and now is None:
        raise FeedError('InjectedTransportRequiresSimulatedClock')
    root.mkdir(parents=True, exist_ok=False)
    (root/'captures').mkdir()
    R.write(root/'policy.json', R.load(policy_path))
    with R.journal_lock(root):
        capture = root/'captures/bootstrap'
        collect(root/'policy.json', config, capture, client=client)
        snapshot, receipt = verify(capture)
        declared = R.load(policy_path)
        eligible = [issuer for issuer in declared['issuers']
                    if len(snapshot['series'].get(issuer['symbol'], [])) >= 253
                    and all(R.supported(b) for b in snapshot['series'][issuer['symbol']][-253:])]
        if len(eligible) < declared['minimumNames'] or len({i['sector'] for i in eligible}) < declared['minimumSectors']:
            raise FeedError('BootstrapSupportBlocked')
        R.register(root/'policy.json', ROOT/'research/new-panel-ranking/results/2026-models.json', capture/'calendar.json',
                   root/'journal', source_commit, now=now)
        record = {'config': config, 'sourceCommit': source_commit, 'policySha256': R.file_hash(root/'policy.json'),
                  'calendarSha256': R.file_hash(root/'journal/calendar.json'), 'scriptSha256': R.file_hash(Path(__file__)),
                  'clockMode': snapshot['clockMode']}
        R.write(root/'installation.json', record)
        R.write(root/'latest.json', {'capture': 'bootstrap'})
    return status(root, now=now)


def latest(root):
    name = R.load(Path(root)/'latest.json')['capture']
    return safe_file(Path(root)/'captures', name)


def refresh(root, client=None):
    root = Path(root)
    config = installation(root)
    client = client or ProviderClient(config['config']['environment'])
    with R.journal_lock(root):
        capture = root/'captures'/uuid.uuid4().hex
        result = collect(root/'policy.json', config['config'], capture, client=client, previous=latest(root))
        if R.file_hash(capture/'calendar.json') != config['calendarSha256']:
            raise FeedError('CalendarRevisionBlocked')
        temporary = root/'latest.next.json'
        R.write(temporary, {'capture': capture.name})
        os.replace(temporary, root/'latest.json')
        return result


def check_capture(root, directory):
    config = installation(root)
    snapshot, receipt = verify(directory)
    if receipt['calendarSha256'] != config['calendarSha256'] or R.file_hash(Path(directory)/'policy.json') != config['policySha256']:
        raise FeedError('InstallationCaptureMismatch')
    if config['clockMode'] == 'ActualUtc' and snapshot['clockMode'] != 'ActualUtc':
        raise FeedError('RehearsalCannotEnterLiveInstallation')
    return snapshot


def forecast(root, session, now=None):
    root = Path(root)
    installation(root)
    now = now or datetime.now(timezone.utc)
    candidates = []
    for directory in (root/'captures').iterdir():
        if not (directory/'receipt.json').exists():
            continue
        snapshot = check_capture(root, directory)
        calendar = R.load(root/'journal/calendar.json')['sessions']
        match = next(s for s in calendar if s['session'] == session)
        cutoff = R.utc(match['closeAt'])+timedelta(hours=1)
        if R.utc(snapshot['capturedAt']) <= cutoff:
            candidates.append((R.utc(snapshot['capturedAt']), directory))
    if not candidates:
        raise FeedError('NoCaptureBeforeDecisionCutoff')
    _, capture = max(candidates, key=lambda item: item[0])
    return R.record_forecast(root/'journal', session, capture/'snapshot.json', capture/'receipt.json', now=now)


def settle(root, now=None):
    root = Path(root)
    capture = latest(root)
    check_capture(root, capture)
    return R.record_outcomes(root/'journal', capture/'snapshot.json', capture/'receipt.json', now=now)


def status(root, now=None):
    root = Path(root)
    config = installation(root)
    now = now or datetime.now(timezone.utc)
    events = R.read_journal(root/'journal')
    recorded = {e['Payload']['session'] for e in events if e['Kind'] == 'RankingDecision'}
    sessions = R.load(root/'journal/calendar.json')['sessions']
    registration = R.utc(R.load(root/'journal/registration.json')['RecordedAtUtc'])
    missed = [s['session'] for i,s in enumerate(sessions[:-1])
              if s['session'][:7] != sessions[i+1]['session'][:7] and registration < R.utc(s['closeAt'])+timedelta(hours=1) < now
              and s['session'] not in recorded]
    return {'installationClockMode': config['clockMode'], 'journal': R.report(root/'journal'),
            'missedMonthlyDecisionSessions': missed, 'predictiveValidation': 'NotEstablished', 'automaticTrading': False}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest='command', required=True)
    preflight = commands.add_parser('preflight')
    preflight.add_argument('--environment', choices=('paper','live'), default='paper')
    init = commands.add_parser('initialize')
    init.add_argument('--policy', type=Path, default=ROOT/'research/prospective-ranking/policy.v2.json')
    init.add_argument('--calendar-start', required=True)
    init.add_argument('--calendar-end', required=True)
    init.add_argument('--environment', choices=('paper','live'), default='paper')
    init.add_argument('--source-commit', required=True)
    init.add_argument('--root', type=Path, required=True)
    for name in ('capture','forecast','settle','status'):
        command = commands.add_parser(name)
        command.add_argument('--root', type=Path, required=True)
        if name == 'forecast':
            command.add_argument('--session', required=True)
    verify_command = commands.add_parser('verify')
    verify_command.add_argument('--capture', type=Path, required=True)
    args = parser.parse_args()
    try:
        if args.command == 'preflight':
            ProviderClient(args.environment)
            result = {'status': 'CredentialsPresentNotYetVerified', 'networkRequests': 0}
        elif args.command == 'initialize':
            config = {'calendarStart': date.fromisoformat(args.calendar_start).isoformat(),
                      'calendarEnd': date.fromisoformat(args.calendar_end).isoformat(), 'environment': args.environment}
            result = initialize(args.root, args.policy, config, args.source_commit)
        elif args.command == 'capture':
            result = refresh(args.root)
        elif args.command == 'forecast':
            result = forecast(args.root, args.session)
        elif args.command == 'settle':
            result = {'outcomesAppended': settle(args.root)}
        elif args.command == 'verify':
            snapshot, receipt = verify(args.capture)
            result = {'status': 'ReplayChecked', 'qualifiedIssuers': len(snapshot['series'])}
        else:
            result = status(args.root)
        print(json.dumps(result, indent=2, allow_nan=False))
        return 0
    except (FeedError, ValueError, OSError) as error:
        print(json.dumps({'status': 'Blocked', 'reason': str(error) if isinstance(error, FeedError) else type(error).__name__}))
        return 2


if __name__ == '__main__':
    raise SystemExit(main())
