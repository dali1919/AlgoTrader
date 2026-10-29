#!/usr/bin/env python3
"""Qualify the native HTTP pipeline with live collection or explicitly retained data.

No synthetic bars, timestamp rewriting, automatic universe reduction or promotion.
The host directory must contain a built Release Host and its dependencies.
"""
import argparse
from datetime import date, datetime, timedelta, timezone
import hashlib
import json
import math
import os
from pathlib import Path
import secrets
import shutil
import signal
import sqlite3
import socket
import subprocess
import time
from urllib.error import HTTPError, URLError
from urllib.parse import quote, urlencode, urlparse
from urllib.request import Request, ProxyHandler, HTTPRedirectHandler, build_opener
from zoneinfo import ZoneInfo

CLASSES = ['StrongBearish', 'Bearish', 'Neutral', 'Bullish', 'StrongBullish']
KEYS = ['TWELVEDATA_API_KEY', 'ALPACA_API_KEY_ID', 'ALPACA_API_SECRET_KEY']
HORIZONS = [dict(name=n, horizonSessions=h, boundaries=b) for n, h, b in (
    ('Short', 5, [-.03, -.01, .01, .03]),
    ('Medium', 63, [-.15, -.05, .05, .15]),
    ('Long', 252, [-.30, -.10, .10, .30]))]


class QualificationError(ValueError):
    pass


class NoRedirects(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def utc():
    return datetime.now(timezone.utc).isoformat()


def instant(value):
    return datetime.fromisoformat(value.replace('Z', '+00:00'))


def require(condition, reason):
    if not condition:
        raise QualificationError(reason)


def save_json(path, value, sensitive=()):
    raw = (json.dumps(value, indent=2, allow_nan=False) + '\n').encode()
    require(not any(secret.encode() in raw for secret in sensitive if secret), 'CredentialInEvidence')
    path.write_bytes(raw)


def failure_detail(error):
    detail = {'errorType': type(error).__name__}
    if isinstance(error, HTTPError):
        detail['httpStatus'] = error.code
    return detail


def is_qualified(report):
    return (report['mode'] == 'live' and bool(report['checks']) and not report['blockers']
            and all(check['passed'] for check in report['checks']))


def validate_prediction(prediction, artifact_id, request_id, decision_at):
    require(prediction.get('requestId') == request_id
            and prediction.get('modelArtifactId') == artifact_id
            and prediction['request']['requestId'] == request_id
            and prediction['request']['modelArtifactId'] == artifact_id, 'PredictionBinding')
    require(prediction.get('usage') == 'ResearchOnly'
            and prediction.get('modelTrainingTemporalMode') == 'HistoricalReconstruction'
            and prediction['forecast'].get('predictiveValidation') == 'NotEstablished', 'ResearchBoundary')
    require(prediction['input'].get('temporalMode') == 'StrictObservedAsOf', 'InputTemporalMode')
    features = prediction['features']['features']
    require(len(features) == 50 and all(math.isfinite(v) for v in features), 'FeatureSchema')
    sources = prediction['input']['sources']
    require(bool(sources) and all(s.get('adjustment') == 'SplitAdjusted'
            and instant(s['recordedAtUtc']) <= instant(decision_at) for s in sources), 'SourceAvailability')
    horizons = prediction['forecast']['horizons']
    require(len(horizons) == 3 and {h['horizonSessions'] for h in horizons} == {5, 63, 252}, 'HorizonCoverage')
    for horizon in horizons:
        probabilities = horizon['probabilities']
        require(set(probabilities) == set(CLASSES)
                and all(math.isfinite(v) and 0 <= v <= 1 for v in probabilities.values())
                and abs(sum(probabilities.values()) - 1) < 1e-9, 'FiveClassDistribution')


def runtime_environment(environment, processor_count):
    require(1 <= processor_count <= 16, 'BoundedRuntimeProcessorCountRequired')
    return dict(environment, DOTNET_PROCESSOR_COUNT=str(processor_count))


class Campaign:
    def __init__(self, args):
        self.args = args
        self.root = args.workspace.resolve()
        self.root.mkdir(parents=True, exist_ok=False)
        self.evidence = self.root / 'evidence'
        self.evidence.mkdir()
        self.token = secrets.token_hex(24)
        self.sensitive = [self.token] + [os.environ[k] for k in KEYS if os.environ.get(k)]
        self.local = build_opener(ProxyHandler({}), NoRedirects())
        url = urlparse(args.url)
        require(url.scheme == 'http' and url.hostname in ('127.0.0.1', 'localhost')
                and not url.username and not url.password and url.path in ('', '/'), 'LoopbackHostRequired')
        self.process = None
        self.log = None
        self.report = {'sourceRevision': args.source_revision, 'mode': args.mode,
                       'startedAtUtc': utc(), 'checks': [], 'blockers': [], 'calls': [],
                       'predictiveValidation': 'NotEstablished', 'usage': 'ResearchOnly',
                       'freshCollectionQualified': False, 'runtimeProcessorCount': args.processor_count,
                       'inferencePasses': args.inference_passes}

    def check(self, name, passed, **details):
        self.report['checks'].append(dict(name=name, passed=bool(passed), **details))
        print(name, 'PASS' if passed else 'FAIL', flush=True)

    def call(self, method, path, body=None, label='call', authenticated=True):
        headers = {'Accept': 'application/json'}
        if authenticated:
            headers['X-Admin-Token'] = self.token
        if body is not None:
            headers['Content-Type'] = 'application/json'
        request = Request(self.args.url + path, method=method, headers=headers,
                          data=None if body is None else json.dumps(body).encode())
        try:
            with self.local.open(request, timeout=self.args.timeout) as response:
                status, raw = response.status, response.read()
        except HTTPError as error:
            status, raw = error.code, error.read()
        require(not any(secret.encode() in raw for secret in self.sensitive), 'CredentialInResponse')
        try:
            result = json.loads(raw)
        except ValueError:
            result = {'nonJsonBodyLength': len(raw)}
        save_json(self.evidence / (label + '.json'),
                  dict(method=method, path=path, httpStatus=status, response=result), self.sensitive)
        self.report['calls'].append(dict(label=label, httpStatus=status))
        return status, result, raw

    def configure(self):
        config_path = (self.args.installation / 'appsettings.json' if self.args.mode == 'retained'
                       else self.args.config)
        config = json.loads(config_path.read_text())
        require(not any(config.get(k) for k in KEYS + ['ALGOTRADER_ADMIN_TOKEN']), 'UseEnvironmentCredentials')
        self.report['hostBinarySha256'] = hashlib.sha256(
            (self.args.host_dir / 'AlgoTrader.Host.dll').read_bytes()).hexdigest()
        self.host = self.root / 'host'
        shutil.copytree(self.args.host_dir, self.host)
        data = self.root / 'data'
        if self.args.mode == 'retained':
            shutil.copytree(self.args.installation / 'data', data)
            self.report['retainedDatabaseSha256'] = {
                p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in sorted(data.glob('*.db'))}
        else:
            data.mkdir()
        config.setdefault('Research', {}).update(Enabled=False, DatabasePath=str(data / 'research.db'))
        config.setdefault('DataHub', {})['Enabled'] = False
        config.setdefault('Persistence', {})['Provider'] = 'Sqlite'
        for domain in ('Risk', 'Equity', 'Macro', 'News', 'Aggregation'):
            config['Persistence'][domain] = {'DatabasePath': str(data / (domain.lower() + '.db'))}
        config['Logging'] = {'LogDirectory': str(self.root / 'logs'),
                             'LogLevel': {'Default': 'Warning', 'System.Net.Http.HttpClient': 'None'}}
        save_json(self.host / 'appsettings.json', config, self.sensitive)
        self.symbols = self.args.symbols or [a['Symbol'] for a in config['DataHub']['Assets']]
        self.report['symbols'] = self.symbols
        self.env = dict(runtime_environment(os.environ, self.args.processor_count),
                        ALGOTRADER_ADMIN_TOKEN=self.token, ASPNETCORE_URLS=self.args.url,
                        ASPNETCORE_ENVIRONMENT='Production', DOTNET_CLI_TELEMETRY_OPTOUT='1')
        # Keep host logs credential-free by disabling all external HTTP request logging.
        self.env['Logging__LogLevel__System__Net__Http__HttpClient'] = 'None'

    def start(self):
        self.log = (self.root / 'host-console.log').open('a')
        self.process = subprocess.Popen([self.args.dotnet, str(self.host / 'AlgoTrader.Host.dll')],
                                        cwd=self.host, env=self.env, stdout=self.log, stderr=self.log,
                                        start_new_session=os.name != 'nt')
        for _ in range(200):
            require(self.process.poll() is None, 'HostExited')
            try:
                with self.local.open(self.args.url + '/health/ready', timeout=1) as response:
                    if response.status == 200:
                        return
            except (OSError, URLError):
                time.sleep(.2)
        raise QualificationError('HostReadinessTimeout')

    def stop(self):
        if self.process is not None:
            if os.name == 'nt':
                self.process.terminate()
            else:
                os.killpg(self.process.pid, signal.SIGTERM)
            try:
                self.process.wait(timeout=15)
            except subprocess.TimeoutExpired:
                if os.name == 'nt':
                    self.process.kill()
                else:
                    os.killpg(self.process.pid, signal.SIGKILL)
                self.process.wait()
            # A launcher can exit before its managed child releases the listener.
            address = urlparse(self.args.url)
            for _ in range(100):
                try:
                    with socket.create_connection((address.hostname, address.port or 80), timeout=.2):
                        time.sleep(.1)
                except OSError:
                    break
            else:
                raise QualificationError('HostListenerDidNotStop')
            self.process = None
        if self.log is not None:
            self.log.close()
            self.log = None

    def collect(self):
        missing = [key for key in KEYS if not os.environ.get(key)]
        if missing:
            self.report['blockers'].append('MissingCredentials:' + ','.join(missing))
            self.check('fresh-provider-collection', False)
            return False
        headers = {'APCA-API-KEY-ID': os.environ['ALPACA_API_KEY_ID'],
                   'APCA-API-SECRET-KEY': os.environ['ALPACA_API_SECRET_KEY']}
        today = datetime.now(timezone.utc).date()
        start = date.fromisoformat(self.args.from_date[:10])
        # No orders/trading endpoint is accessed. Raw calendar and capture times are retained.
        base = ('https://paper-api.alpaca.markets' if self.args.alpaca_account == 'paper'
                else 'https://api.alpaca.markets')
        url = base + '/v2/calendar?' + urlencode({'start': start, 'end': today + timedelta(days=370)})
        with build_opener(NoRedirects()).open(Request(url, headers=headers), timeout=30) as response:
            raw = response.read()
        received = utc()
        require(not any(secret.encode() in raw for secret in self.sensitive), 'CredentialInCalendar')
        (self.evidence / 'calendar-raw.json').write_bytes(raw)
        sessions = {row['date']: row for row in json.loads(raw)}
        days = []
        day = start
        end = today + timedelta(days=370)
        while day <= end:
            row = sessions.get(day.isoformat())
            item = dict(date=day.isoformat(), openUtc=None, closeUtc=None,
                        closureReason='NonSessionInAlpacaCalendar' if row is None else None)
            if row is not None:
                for target, field in [('openUtc', 'open'), ('closeUtc', 'close')]:
                    item[target] = datetime.fromisoformat(str(day) + 'T' + row[field]).replace(
                        tzinfo=ZoneInfo('America/New_York')).astimezone(timezone.utc).isoformat()
            days.append(item)
            day += timedelta(days=1)
        digest = hashlib.sha256(raw).hexdigest()
        calendar = dict(id='qualification-' + digest, calendarId=self.args.calendar_id,
                        timeZoneId='America/New_York', source='Alpaca calendar live qualification',
                        **{'from': str(start), 'to': str(end)}, days=days,
                        referenceSources=[dict(versionId=digest, publisher='Alpaca',
                        url=base + '/v2/calendar', publishedAtUtc=received, capturedAtUtc=received,
                        contentSha256=digest, **{'from': str(start), 'to': str(end)})])
        status, _, _ = self.call('POST', '/api/calendars/snapshots', calendar, 'calendar-import')
        self.check('calendar-import', status == 200)
        if status != 200:
            return False
        status, result, _ = self.call('POST', '/api/data/market/bootstrap', label='bootstrap')
        self.check('bootstrap-http', status == 200)
        # HTTP success alone does not qualify coverage: all requested training inputs must pass.
        return status == 200

    def run(self):
        try:
            self.configure()
            self.start()
            status, _, _ = self.call('POST', '/api/technical/predictions', {}, 'unauthenticated', False)
            self.check('admin-authentication', status == 401)
            if self.args.mode == 'live' and not self.collect():
                return
            retained_models, predictions = [], []
            for algorithm in (0, 1):
                training = dict(symbols=self.symbols, **{'from': self.args.from_date},
                                dataThrough=self.args.data_through, calibrationStart=self.args.calibration_start,
                                validationStart=self.args.validation_start, horizons=HORIZONS,
                                algorithm=algorithm, temporalMode='HistoricalReconstruction')
                status, artifact, _ = self.call('POST', '/api/technical/models/train', training,
                                                'train-' + str(algorithm))
                self.check('training-' + str(algorithm), status == 200)
                if status != 200:
                    continue
                artifact_id = artifact['id']
                status, model, model_raw = self.call('GET', '/api/technical/models/' + quote(artifact_id),
                                                    label='model-' + str(algorithm))
                self.check('model-read-' + str(algorithm), status == 200
                           and len(model.get('modelSet', {}).get('models', [])) == 3)
                if self.args.mode == 'live' and status == 200:
                    self.check('fresh-source-recording-' + str(algorithm),
                        all(instant(source['recordedAtUtc']) >= instant(self.report['startedAtUtc'])
                            for entry in model['trainingInputs'] for source in entry['sources']))
                retained_models.append((artifact_id, model_raw))
                if status != 200:
                    continue
                for inference_pass in range(self.args.inference_passes):
                    for symbol in self.symbols:
                        request_id = 'qualification-' + str(algorithm) + '-' + symbol + '-pass' + str(inference_pass)
                        request = dict(requestId=request_id, modelArtifactId=artifact_id, symbol=symbol,
                                       **{'from': self.args.from_date}, decisionAt=utc(), temporalMode='StrictObservedAsOf')
                        status, prediction, raw = self.call('POST', '/api/technical/predictions', request, request_id)
                        passed = status == 200
                        reason = None
                        if passed:
                            try:
                                validate_prediction(prediction, artifact_id, request_id, request['decisionAt'])
                            except (QualificationError, KeyError, TypeError) as error:
                                passed, reason = False, type(error).__name__
                        self.check(request_id, passed, httpStatus=status, reason=reason)
                        if passed:
                            predictions.append((request, raw))
            self.stop()
            self.start()
            for index, (artifact_id, raw) in enumerate(retained_models):
                status, _, reloaded = self.call('GET', '/api/technical/models/' + quote(artifact_id),
                                                label='restart-model-' + str(index))
                self.check('restart-model-' + str(index), status == 200 and raw == reloaded)
            for request, raw in predictions:
                key = request['requestId']
                status, _, read = self.call('GET', '/api/technical/predictions/' + quote(key), label='read-' + key)
                replay_status, _, replay = self.call('POST', '/api/technical/predictions', request, 'replay-' + key)
                conflict_status, _, _ = self.call('POST', '/api/technical/predictions',
                    dict(request, symbol='REQUEST-ID-REBINDING'), 'conflict-' + key)
                self.check('restart-' + key, status == replay_status == 200 and raw == read == replay
                           and conflict_status == 409)
            self.stop()
            for database in sorted((self.root / 'data').glob('*.db')):
                with sqlite3.connect('file:' + str(database) + '?mode=ro', uri=True) as connection:
                    integrity = connection.execute('PRAGMA integrity_check').fetchall()
                    foreign_keys = connection.execute('PRAGMA foreign_key_check').fetchall()
                    self.check('sqlite-' + database.name, integrity == [('ok',)] and not foreign_keys)
                    if database.name == 'risk.db':
                        exists = connection.execute(
                            "SELECT 1 FROM sqlite_master WHERE type='table' AND name='ml_registry'").fetchone()
                        row = (connection.execute('SELECT current_id FROM ml_registry WHERE engine=?',
                               ('technical-native-v1',)).fetchone() if exists else None)
                        self.check('no-model-promotion', row is None or row[0] is None)
            self.report['predictionCount'] = len(predictions)
            self.report['distributionCount'] = len(predictions) * 3
            self.check('complete-prediction-panel', len(predictions) == 2 * len(self.symbols) * self.args.inference_passes)
        except Exception as error:
            # Exception messages may contain credential-bearing URLs. Retain type only.
            self.report['blockers'].append(type(error).__name__)
            self.report['failure'] = failure_detail(error)
        finally:
            self.stop()
            self.report['finishedAtUtc'] = utc()
            self.report['freshCollectionQualified'] = is_qualified(self.report)
            save_json(self.evidence / 'summary.json', self.report, self.sensitive)
        return self.report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--mode', choices=['live', 'retained'], required=True)
    parser.add_argument('--host-dir', type=Path, required=True)
    parser.add_argument('--workspace', type=Path, required=True, help='Must not exist; contains isolated host/data/evidence')
    parser.add_argument('--source-revision', required=True, help='Exact verified source SHA of the built host')
    parser.add_argument('--config', type=Path, help='Credential-free live configuration')
    parser.add_argument('--installation', type=Path, help='Retained installation containing appsettings.json and data/')
    parser.add_argument('--dotnet', default='dotnet')
    parser.add_argument('--url', default='http://127.0.0.1:5297')
    parser.add_argument('--timeout', type=int, default=900)
    parser.add_argument('--processor-count', type=int, default=4, choices=range(1, 17),
                        help='Bound the Host GC/thread-pool processor profile; model training threads remain unchanged')
    parser.add_argument('--inference-passes', type=int, default=1, choices=range(1, 4),
                        help='Distinct persisted inference requests per symbol/algorithm before restart')
    parser.add_argument('--symbols', nargs='+')
    parser.add_argument('--from-date', default='2020-01-01T00:00:00Z')
    parser.add_argument('--data-through', required=True)
    parser.add_argument('--calibration-start', default='2024-01-01T00:00:00Z')
    parser.add_argument('--validation-start', default='2026-01-01T00:00:00Z')
    parser.add_argument('--calendar-id', default='US_EQUITY')
    parser.add_argument('--alpaca-account', choices=['paper', 'live'], default='paper')
    args = parser.parse_args()
    if (args.mode == 'live' and args.config is None
            or args.mode == 'retained' and args.installation is None):
        parser.error('The selected mode requires --config or --installation')
    campaign = Campaign(args)
    campaign.run()
    print(json.dumps(campaign.report, indent=2))
    return 0 if campaign.report['freshCollectionQualified'] else 2


if __name__ == '__main__':
    raise SystemExit(main())
