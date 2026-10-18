"""Certification acquisition policies must not silently widen evidence claims."""
import copy
import json
from pathlib import Path
import sys
import unittest
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from certification_providers import build_plan, load_credentials, probe_provider


class CertificationProviderTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.configuration = json.loads((Path(__file__).resolve().parents[2] / 'docs/certification/LOT2_PROVIDERS.json').read_text())

    def test_exact_ten_instruments_and_since_2000_scope_are_planned(self):
        plan = build_plan(self.configuration)
        self.assertEqual(plan['Scope']['From'], '2000-01-01')
        self.assertEqual(len(plan['Scope']['Instruments']), 10)
        self.assertEqual({x['Kind'] for x in plan['Instruments']}, {'Stock', 'Index', 'ETF', 'Bond'})
        self.assertFalse(plan['ReleaseEligible'])

    def test_daily_pair_excludes_weekly_and_alpaca_before_2016(self):
        plan = build_plan(self.configuration)
        rows = [x for x in plan['Requests'] if x['InstrumentId'] == 'US-AAPL']
        self.assertEqual({x['Provider'] for x in rows}, {'TwelveData', 'Alpaca'})
        self.assertTrue(all(x['From'] >= '2016-01-01' for x in rows if x['Provider'] == 'Alpaca'))
        self.assertTrue(all(x['Parameters'].get('feed') == 'sip' for x in rows if x['Provider'] == 'Alpaca'))
        self.assertTrue(all(x['Convention'] == 'Raw' for x in rows))

    def test_missing_bonds_and_delisted_prices_are_explicit_not_proxies(self):
        plan = build_plan(self.configuration)
        for instrument in ('US-LEH', 'UST-912810FJ2', 'UST-912810FM5'):
            self.assertTrue(any(x['InstrumentId'] == instrument for x in plan['Unresolved']))
            self.assertFalse(any(x['InstrumentId'] == instrument for x in plan['Requests']))

    def test_twelve_data_requests_are_bounded_below_5000_daily_rows(self):
        from datetime import date
        rows = [x for x in build_plan(self.configuration)['Requests'] if x['Provider'] == 'TwelveData']
        self.assertTrue(rows)
        self.assertTrue(all((date.fromisoformat(x['To']) - date.fromisoformat(x['From'])).days < 366 for x in rows))
        self.assertTrue(all(x['Parameters']['adjust'] == 'none' for x in rows))

    def test_future_scope_and_duplicate_inventory_are_rejected(self):
        for change in ('future', 'duplicate'):
            config = copy.deepcopy(self.configuration)
            if change == 'future': config['Scope']['To'] = '2099-01-01'
            else: config['Instruments'].append(config['Instruments'][0])
            with self.assertRaises(ValueError): build_plan(config)

    def test_credential_environment_overrides_file_and_never_enters_plan(self):
        credentials = load_credentials({'TWELVEDATA_API_KEY':'old'}, {'TWELVEDATA_API_KEY':'sensitive-test-key'})
        self.assertEqual(credentials['TWELVEDATA_API_KEY'], 'sensitive-test-key')
        self.assertNotIn('sensitive-test-key', json.dumps(build_plan(self.configuration)))

    def test_http_200_provider_error_is_not_success(self):
        def transport(*args): return 200, b'{"status":"error","code":429,"message":"quota"}'
        row = probe_provider('TwelveData', {'TWELVEDATA_API_KEY':'sensitive-test-key'}, transport)
        self.assertFalse(row['Accepted'])
        self.assertEqual(row['ProviderCode'], 429)
        self.assertNotIn('sensitive-test-key', json.dumps(row))

    def test_probe_redacts_echoed_credentials_and_preserves_payload_hash(self):
        def transport(*args): return 401, b'{"message":"sensitive-test-key"}'
        row = probe_provider('TwelveData', {'TWELVEDATA_API_KEY':'sensitive-test-key'}, transport)
        self.assertNotIn('sensitive-test-key', json.dumps(row))
        self.assertTrue(row['RawResponseSha256'])
        self.assertFalse(row['Accepted'])

    def test_missing_credentials_make_no_network_call(self):
        def transport(*args): raise AssertionError('Network must not be called')
        self.assertEqual(probe_provider('Alpaca', {}, transport)['Status'], 'MissingCredentials')

    def test_success_requires_nonempty_data_and_partial_probe_never_certifies_scope(self):
        def empty(*args): return 200, b'{"bars":{}}'
        def rows(*args): return 200, b'{"bars":{"AAPL":[{"t":"2016-01-04T05:00:00Z","c":100}]}}'
        credentials = {'ALPACA_API_KEY_ID':'key', 'ALPACA_API_SECRET_KEY':'secret'}
        self.assertFalse(probe_provider('Alpaca', credentials, empty)['Accepted'])
        result = probe_provider('Alpaca', credentials, rows)
        self.assertTrue(result['Accepted'])
        self.assertFalse(result['ReleaseEligible'])

    def test_incompatible_feed_or_adjustment_policy_is_rejected(self):
        config = copy.deepcopy(self.configuration)
        config['Providers']['Alpaca']['Feed'] = 'iex'
        with self.assertRaises(ValueError): build_plan(config)

    def test_malformed_provider_shape_is_a_failed_probe(self):
        def transport(*args): return 200, b'[]'
        self.assertFalse(probe_provider('TwelveData', {'TWELVEDATA_API_KEY':'test'}, transport)['Accepted'])

    def test_before_2016_independent_daily_reference_remains_an_explicit_gap(self):
        plan = build_plan(self.configuration)
        for instrument in ('US-AAPL', 'US-XOM', 'US-ETF-SPY', 'US-ETF-QQQ', 'US-ETF-GLD'):
            self.assertTrue(any(row['InstrumentId'] == instrument and row.get('From') == '2000-01-01'
                                and row.get('To') == '2015-12-31' for row in plan['Unresolved']))


if __name__ == '__main__': unittest.main()
