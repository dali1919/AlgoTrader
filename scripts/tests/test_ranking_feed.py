import copy
import importlib.util
import json
import tempfile
import unittest
from unittest.mock import MagicMock, patch
from urllib.error import HTTPError
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location('ranking_feed', ROOT/'scripts/ranking-feed.py')
F = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(F)


class FixtureClient:
    def __init__(self, now):
        self.now = now
        self.calls = []
        self.calendar = []
        day = datetime(2025, 1, 1, tzinfo=timezone.utc)
        while len(self.calendar) < 500:
            if day.weekday() < 5:
                self.calendar.append({'date': day.date().isoformat(), 'open': '09:30', 'close': '16:00'})
            day += timedelta(days=1)
        self.actions = {'corporate_actions': {}, 'next_page_token': None}
        self.bad_symbol = None
        self.page = False
        self.disagree = False

    def request(self, kind, query):
        self.calls.append((kind, copy.deepcopy(query)))
        if kind == 'calendar':
            value = self.calendar
        elif kind == 'actions':
            value = self.actions
        elif kind == 'reference':
            bars = {}
            for symbol in query['symbols'].split(','):
                bars[symbol] = [{'t': s['date']+'T05:00:00Z', 'o': 100., 'h': 101., 'l': 99.,
                                 'c': 100. + (1 if self.disagree else 0)}
                                for s in self.calendar if s['date'] <= query['end'][:10]]
            value = {'bars': bars, 'next_page_token': None}
        else:
            symbol = query['symbol']
            if symbol == self.bad_symbol:
                raise F.FeedError('ProviderAccessDenied')
            value = {'meta': {'symbol': symbol, 'currency': 'USD', 'interval': '1day', 'exchange_timezone': 'America/New_York'},
                     'values': [{'datetime': s['date'], 'open': '100', 'high': '101', 'low': '99', 'close': '100'}
                                for s in reversed(self.calendar) if s['date'] <= query['end_date']]}
        return json.dumps(value).encode(), self.now


class RankingFeedTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.policy = ROOT/'research/prospective-ranking/policy.v1.json'
        self.now = datetime(2026, 2, 27, 21, 30, tzinfo=timezone.utc)
        self.client = FixtureClient(self.now)
        self.config = {'calendarStart': '2025-01-01', 'calendarEnd': '2026-12-31', 'environment': 'paper'}

    def collect(self, name='capture', previous=None):
        return F.collect(self.policy, self.config, self.root/name, client=self.client, previous=previous)

    def test_collect_replays_raw_sources_and_forces_raw_prices_sip_and_all_actions(self):
        result = self.collect()
        snapshot, receipt = F.verify(self.root/'capture')
        self.assertEqual(len(snapshot['series']), 19)
        self.assertEqual(receipt['status'], 'ReviewedNormalizedCapture')
        self.assertEqual(result['status'], 'CapturedAndChecked')
        for kind, query in self.client.calls:
            if kind == 'prices':
                self.assertEqual(query['adjust'], 'none')
            if kind == 'reference':
                self.assertEqual(query['feed'], 'sip')
                self.assertEqual(query['adjustment'], 'raw')
            if kind == 'actions':
                self.assertEqual(query['data_quality'], 'all')
                self.assertNotIn('types', query)

    def test_calendar_early_close_and_new_york_dst_are_preserved(self):
        calendar = F.normalize_calendar([{'date': '2026-03-06', 'open': '09:30', 'close': '16:00'},
                                         {'date': '2026-03-09', 'open': '09:30', 'close': '13:00'}])
        self.assertEqual(calendar['sessions'][0]['closeAt'], '2026-03-06T21:00:00+00:00')
        self.assertEqual(calendar['sessions'][1]['closeAt'], '2026-03-09T17:00:00+00:00')

    def test_cash_uses_ex_date_not_process_date_and_unverified_splits_remain_visible(self):
        self.client.actions['corporate_actions'] = {
            'cash_dividends': [{'id': 'cash1', 'symbol': 'ORCL', 'rate': '2', 'ex_date': '2026-02-26', 'process_date': '2026-02-20'}],
            'forward_splits': [{'id': 'split1', 'symbol': 'CSCO', 'new_rate': '2', 'old_rate': '1', 'ex_date': '2026-02-26'}]}
        self.collect()
        snapshot, _ = F.verify(self.root/'capture')
        self.assertEqual(snapshot['series']['ORCL'][-2]['cash'], 2.)
        self.assertEqual(snapshot['series']['CSCO'][-2]['split'], 2.)
        self.assertFalse(snapshot['series']['CSCO'][-2]['actionVerified'])

    def test_unknown_or_incomplete_events_never_become_silent_zero_cash(self):
        for event in [{'id': 'x', 'symbol': 'ORCL', 'rate': '1'}, {'id': 'y', 'symbol': 'ORCL', 'ex_date': '2026-02-26'}]:
            self.client.actions = {'corporate_actions': {'cash_dividends': [event]}}
            with self.subTest(event=event), self.assertRaises(F.FeedError):
                self.collect(name=event['id'])
        self.client.actions = {'corporate_actions': {'new_action_kind': [{'id': 'z', 'symbol': 'ORCL'}]}}
        with self.assertRaises(F.FeedError):
            self.collect('unknown')

    def test_source_tampering_and_derived_snapshot_tampering_fail_replay(self):
        self.collect()
        snapshot = self.root/'capture/snapshot.json'
        snapshot.write_text('{}')
        with self.assertRaises(F.FeedError):
            F.verify(self.root/'capture')
        raw = next((self.root/'capture/raw').glob('*.json'))
        raw.write_text('{}')
        with self.assertRaises(F.FeedError):
            F.verify(self.root/'capture')

    def test_stable_economic_prefix_keeps_first_observation_time_and_revisions_do_not(self):
        self.collect('one')
        original, _ = F.verify(self.root/'one')
        self.client.now += timedelta(minutes=10)
        self.collect('two', previous=self.root/'one')
        current, _ = F.verify(self.root/'two')
        self.assertEqual(original['series'], current['series'])
        self.client.disagree = True
        self.collect('three', previous=self.root/'two')
        revised, receipt = F.verify(self.root/'three')
        self.assertNotIn('ORCL', revised['series'])
        self.assertEqual(len(receipt['evidence']['issuerIssues']), 19)

    def test_failure_retains_audit_and_never_issues_partial_action_qualification(self):
        self.client.actions = {'message': 'subscription required'}
        with self.assertRaises(F.FeedError):
            self.collect()
        self.assertEqual(F.R.load(self.root/'capture/failure.json')['status'], 'Blocked')
        self.assertFalse((self.root/'capture/receipt.json').exists())

    def test_primary_failure_is_explicit_no_automatic_change_to_iex_or_another_basis(self):
        self.client.bad_symbol = 'ORCL'
        self.collect()
        snapshot, receipt = F.verify(self.root/'capture')
        self.assertNotIn('ORCL', snapshot['series'])
        self.assertEqual(receipt['evidence']['issuerIssues'][0]['symbol'], 'ORCL')

    def test_missing_credentials_fail_before_network_and_do_not_expose_values(self):
        with self.assertRaises(F.FeedError) as error:
            F.ProviderClient('paper', environment={})
        self.assertIn('TWELVEDATA_API_KEY', str(error.exception))

    def test_pagination_repeated_tokens_and_duplicate_events_fail_closed(self):
        self.client.actions['next_page_token'] = 'again'
        with self.assertRaises(F.FeedError):
            self.collect()
        self.client.actions = {'corporate_actions': {'cash_dividends': [
            {'id': 'same', 'symbol': 'ORCL', 'rate': 1, 'ex_date': '2026-02-26'}]*2}}
        with self.assertRaises(F.FeedError):
            self.collect('duplicate')

    def test_install_capture_forecast_settle_and_restart_work_with_injected_transport(self):
        installation = self.root/'installation'
        F.initialize(installation, self.policy, self.config, 'a'*40, client=self.client, now=self.now)
        # Actual first forecast is a later decision, never the bootstrap date.
        self.client.now = datetime(2026, 3, 31, 20, 30, tzinfo=timezone.utc)
        F.refresh(installation, client=self.client)
        event = F.forecast(installation, '2026-03-31', now=datetime(2026, 3, 31, 21, 0, 1, tzinfo=timezone.utc))
        self.assertEqual(event['Payload']['status'], 'ForecastRecorded')
        self.client.now = datetime(2026, 7, 1, 21, 30, tzinfo=timezone.utc)
        F.refresh(installation, client=self.client)
        count = F.settle(installation, now=self.client.now)
        self.assertEqual(count, 1)
        self.assertEqual(F.settle(installation, now=self.client.now), 0)
        self.assertEqual(F.status(installation, now=self.client.now)['journal']['completeCohorts'], 1)

    def test_installation_rejects_calendar_revision_and_preserves_existing_journal(self):
        installation = self.root/'installation'
        F.initialize(installation, self.policy, self.config, 'a'*40, client=self.client, now=self.now)
        self.client.calendar[-1]['close'] = '13:00'
        with self.assertRaises(F.FeedError):
            F.refresh(installation, client=self.client)
        self.assertEqual(F.R.read_journal(installation/'journal'), [])

    def test_replay_rejects_changed_adjustment_and_unfinished_page_chain(self):
        self.collect()
        manifest_path = self.root/'capture/manifest.json'
        original = F.R.load(manifest_path)
        for mutation in ('adjustment', 'pagination'):
            manifest = copy.deepcopy(original)
            record = next(r for r in manifest['records'] if r['kind'] == 'reference')
            if mutation == 'adjustment':
                record['query']['adjustment'] = 'all'
            else:
                raw = self.root/'capture'/record['path']
                document = F.R.load(raw)
                document['next_page_token'] = 'unfinished'
                raw.write_text(json.dumps(document))
                record['sha256'] = F.R.file_hash(raw)
            manifest_path.write_text(json.dumps(manifest))
            receipt_path = self.root/'capture/receipt.json'
            receipt = F.R.load(receipt_path)
            receipt['sourceManifestSha256'] = F.R.file_hash(manifest_path)
            receipt_path.write_text(json.dumps(receipt))
            with self.subTest(mutation=mutation), self.assertRaises(F.FeedError):
                F.verify(self.root/'capture')

    def test_injected_transport_requires_simulated_registration_and_missed_dates_are_visible(self):
        with self.assertRaises(F.FeedError):
            F.initialize(self.root/'unsafe', self.policy, self.config, 'a'*40, client=self.client)
        installation = self.root/'safe'
        F.initialize(installation, self.policy, self.config, 'a'*40, client=self.client, now=self.now)
        report = F.status(installation, now=datetime(2026, 4, 1, tzinfo=timezone.utc))
        self.assertIn('2026-03-31', report['missedMonthlyDecisionSessions'])
        self.assertFalse(report['automaticTrading'])

    def test_http_errors_are_redacted_and_secrets_cannot_enter_retained_bodies(self):
        keys = dict(zip(F.REQUIRED_KEYS, ['td-secret', 'id-secret', 'alpaca-secret']))
        client = F.ProviderClient('paper', environment=keys)
        client.opener = MagicMock()
        client.opener.open.side_effect = HTTPError('https://host/?apikey=td-secret', 403, 'td-secret', {}, None)
        with self.assertRaises(F.FeedError) as error:
            client.request('prices', {'symbol': 'ORCL'})
        self.assertNotIn('td-secret', str(error.exception))
        self.assertIn('403', str(error.exception))
        client.opener.open.side_effect = None
        client.opener.open.return_value.__enter__.return_value.read.return_value = b'{"error":"td-secret"}'
        with self.assertRaises(F.FeedError):
            client.request('prices', {'symbol': 'ORCL'})

    def test_transient_http_retries_are_bounded_and_raw_response_time_is_actual(self):
        client = F.ProviderClient('paper', environment=dict(zip(F.REQUIRED_KEYS, ['td-secret', 'id-secret', 'alpaca-secret'])))
        response = MagicMock()
        response.__enter__.return_value.read.return_value = b'[]'
        client.opener = MagicMock()
        client.opener.open.side_effect = [HTTPError('https://host', 429, '', {}, None), response]
        with patch.object(F.time, 'sleep') as sleep:
            body, observed = client.request('calendar', {'start':'2026-01-01'})
        self.assertEqual(body, b'[]')
        self.assertEqual(client.requests, 2)
        self.assertTrue(sleep.called)
        self.assertLessEqual(observed, datetime.now(timezone.utc))

    def test_bootstrap_requires_253_sessions_and_sufficient_action_eligible_support(self):
        self.client.calendar = [s for s in self.client.calendar if s['date'] >= '2026-02-01']
        with self.assertRaises(F.FeedError):
            F.initialize(self.root/'short', self.policy, self.config, 'a'*40, client=self.client, now=self.now)
        self.assertFalse((self.root/'short/journal').exists())


if __name__ == '__main__':
    unittest.main()
