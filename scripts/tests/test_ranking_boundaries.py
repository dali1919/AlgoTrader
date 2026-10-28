"""Regression tests driven by the authenticated 2026-10-28 provider capture."""
import copy
import json
import sys
import tempfile
import unittest
from datetime import datetime, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).parent))
from test_ranking_feed import F, FixtureClient, ROOT


class ExclusiveDateClient(FixtureClient):
    def request(self, kind, query):
        raw, received = super().request(kind, query)
        if kind == 'prices' and len(query['end_date']) == 10:
            document = json.loads(raw)
            document['values'] = [b for b in document['values'] if b['datetime'] < query['end_date']]
            raw = json.dumps(document).encode()
        return raw, received


class RankingBoundaryTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.client = ExclusiveDateClient(datetime(2026, 2, 27, 21, 30, tzinfo=timezone.utc))
        self.policy = ROOT/'research/prospective-ranking/policy.v2.json'
        self.config = {'calendarStart':'2025-01-01', 'calendarEnd':'2026-12-31', 'environment':'paper'}

    def test_explicit_exchange_day_bounds_include_last_completed_session(self):
        F.collect(self.policy, self.config, self.root/'capture', client=self.client)
        snapshot, _ = F.verify(self.root/'capture')
        self.assertEqual(len(snapshot['series']), 19)
        self.assertTrue(all(bars[-1]['session'] == '2026-02-27' for bars in snapshot['series'].values()))
        for kind, query in self.client.calls:
            if kind == 'prices':
                self.assertEqual(query['start_date'], '2025-01-01T00:00:00')
                self.assertEqual(query['end_date'], '2026-02-27T23:59:59')

    def test_replay_rejects_rebound_date_only_primary_query(self):
        F.collect(self.policy, self.config, self.root/'capture', client=self.client)
        path = self.root/'capture/manifest.json'
        manifest = F.R.load(path)
        record = next(r for r in manifest['records'] if r['kind'] == 'prices')
        record['query']['end_date'] = '2026-02-27'
        path.write_text(json.dumps(manifest))
        receipt_path = self.root/'capture/receipt.json'
        receipt = F.R.load(receipt_path)
        receipt['sourceManifestSha256'] = F.R.file_hash(path)
        receipt_path.write_text(json.dumps(receipt))
        with self.assertRaisesRegex(F.FeedError, 'PrimaryRequestChanged'):
            F.verify(self.root/'capture')

    def test_three_disagreeing_issuers_are_quarantined_with_all_field_evidence(self):
        request = self.client.request
        def disagreements(kind, query):
            raw, received = request(kind, query)
            document = json.loads(raw)
            if kind == 'reference':
                document['bars']['QCOM'][-1]['l'] += .64
                document['bars']['EMR'][-1]['o'] += .10
                document['bars']['EMR'][-2]['o'] += .12
                document['bars']['SO'][-1]['h'] += .04
            return json.dumps(document).encode(), received
        self.client.request = disagreements
        F.initialize(self.root/'installation', self.policy, self.config, 'a'*40,
                     client=self.client, now=self.client.now)
        capture = F.latest(self.root/'installation')
        snapshot, receipt = F.verify(capture)
        self.assertEqual(len(snapshot['series']), 16)
        self.assertFalse({'QCOM', 'EMR', 'SO'} & set(snapshot['series']))
        issues = {i['symbol']:i for i in receipt['evidence']['issuerIssues']}
        self.assertEqual(set(issues), {'QCOM', 'EMR', 'SO'})
        self.assertEqual(sum(len(i['disagreements']) for i in issues.values()), 4)
        self.assertTrue(all(i['reason'] == 'RawOhlcDisagreement' for i in issues.values()))
        for issue in issues.values():
            for detail in issue['disagreements']:
                self.assertGreater(detail['absoluteDifference'], detail['tolerance'])
                self.assertIn(detail['field'], ('open', 'high', 'low', 'close'))
        self.assertFalse(F.status(self.root/'installation', now=self.client.now)['automaticTrading'])

    def test_merger_entitlement_belongs_to_acquiree_not_existing_acquirer_holders(self):
        self.client.actions = {'corporate_actions': {
            'cash_mergers': [{'id':'cash', 'acquirer_symbol':'MRK', 'acquiree_symbol':'OUTSIDE',
                              'effective_date':'2026-02-26', 'rate':53}],
            'stock_mergers': [{'id':'stock', 'acquirer_symbol':'VZ', 'acquiree_symbol':'ORCL',
                               'effective_date':'2026-02-25', 'acquirer_rate':.5, 'acquiree_rate':1}]}}
        F.collect(self.policy, self.config, self.root/'capture', client=self.client)
        snapshot, receipt = F.verify(self.root/'capture')
        self.assertEqual(snapshot['series']['MRK'][-2]['action'], 'None')
        self.assertEqual(snapshot['series']['MRK'][-2]['cash'], 0.)
        self.assertEqual(snapshot['series']['VZ'][-3]['action'], 'None')
        self.assertEqual(snapshot['series']['ORCL'][-3]['action'], 'stock_mergers')
        context = receipt['evidence']['informationalActions']
        self.assertEqual({r['id'] for r in context}, {'cash', 'stock'})
        self.assertEqual({s for r in context for s in r['symbols']}, {'MRK', 'VZ'})

    def test_acquirer_context_does_not_conflict_with_own_same_day_dividend(self):
        self.client.actions = {'corporate_actions': {
            'cash_mergers':[{'id':'merger', 'acquirer_symbol':'MRK', 'acquiree_symbol':'OUTSIDE',
                             'effective_date':'2026-02-26', 'rate':53}],
            'cash_dividends':[{'id':'dividend', 'symbol':'MRK', 'ex_date':'2026-02-26', 'rate':.85}]}}
        F.collect(self.policy, self.config, self.root/'capture', client=self.client)
        snapshot, _ = F.verify(self.root/'capture')
        self.assertEqual(snapshot['series']['MRK'][-2]['cash'], .85)

    def test_missing_or_ambiguous_merger_roles_cannot_be_ignored_as_context(self):
        for index, roles in enumerate(({'acquirer_symbol':'MRK'},
                                       {'acquirer_symbol':'MRK','acquiree_symbol':'MRK'})):
            self.client.actions = {'corporate_actions': {'cash_mergers':[
                {'id':'broken', 'effective_date':'2026-02-26', 'rate':53, **roles}]}}
            with self.subTest(roles=roles), self.assertRaisesRegex(F.FeedError, 'IncompleteOrAmbiguousMergerRoles'):
                F.collect(self.policy, self.config, self.root/str(index), client=self.client)


if __name__ == '__main__':
    unittest.main()
