"""Regression controls for first-observation continuity and append-only v2 settlement."""
import copy
import importlib.util
import json
import sys
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).parent))
from test_ranking_feed import F, FixtureClient


class RankingRecoveryTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.policy = ROOT/'research/prospective-ranking/policy.v2.json'
        self.config = {'calendarStart':'2025-01-01', 'calendarEnd':'2026-12-31', 'environment':'paper'}
        self.client = FixtureClient(datetime(2026, 2, 27, 21, 30, tzinfo=timezone.utc))

    def collect(self, name, previous=None):
        path = self.root/name
        F.collect(self.policy, self.config, path, client=self.client, previous=previous)
        return path

    def test_outage_then_identical_return_preserves_first_seen_without_filling_missing_capture(self):
        a = self.collect('a')
        original, _ = F.verify(a)
        self.client.now += timedelta(minutes=5)
        self.client.bad_symbol = 'ORCL'
        b = self.collect('b', a)
        missing, _ = F.verify(b)
        self.assertNotIn('ORCL', missing['series'])
        self.client.now += timedelta(minutes=5)
        self.client.bad_symbol = None
        c = self.collect('c', b)
        recovered, _ = F.verify(c)
        self.assertEqual(original['series']['ORCL'], recovered['series']['ORCL'])

    def initialize_forecast(self):
        root=self.root/'installation'
        F.initialize(root,self.policy,self.config,'a'*40,client=self.client,now=self.client.now)
        self.client.now=datetime(2026,3,31,20,30,tzinfo=timezone.utc)
        F.refresh(root,client=self.client)
        F.forecast(root,'2026-03-31',now=datetime(2026,3,31,21,0,1,tzinfo=timezone.utc))
        return root

    def test_original_cohort_settles_after_issuer_outage_and_recovery(self):
        root=self.initialize_forecast()
        original=copy.deepcopy(F.R.read_journal(root/'journal')[0])
        self.client.now=datetime(2026,4,1,20,30,tzinfo=timezone.utc)
        self.client.bad_symbol='ORCL'
        F.refresh(root,client=self.client)
        self.assertNotIn('ORCL',F.verify(F.latest(root))[0]['series'])
        self.client.now=datetime(2026,7,1,21,30,tzinfo=timezone.utc)
        self.client.bad_symbol=None
        F.refresh(root,client=self.client)
        self.assertEqual(F.settle(root,now=self.client.now),1)
        events=F.R.read_journal(root/'journal')
        self.assertEqual(events[0],original)
        self.assertEqual(events[-1]['Payload']['status'],'Complete')
        self.assertEqual(len(events[-1]['Payload']['members']),19)
        self.assertEqual(F.settle(root,now=self.client.now),0)

    def test_recovered_genuine_price_revision_is_still_a_review_incident(self):
        root=self.initialize_forecast()
        self.client.now=datetime(2026,4,1,20,30,tzinfo=timezone.utc)
        self.client.bad_symbol='ORCL'
        F.refresh(root,client=self.client)
        self.client.bad_symbol=None
        self.client.now=datetime(2026,7,1,21,30,tzinfo=timezone.utc)
        request=self.client.request
        def revised(kind,query):
            raw,received=request(kind,query)
            document=json.loads(raw)
            if kind=='prices' and query['symbol']=='ORCL':
                document['values'][-1]['close']='100.5'
            if kind=='reference':
                document['bars']['ORCL'][0]['c']=100.5
            return json.dumps(document).encode(),received
        self.client.request=revised
        F.refresh(root,client=self.client)
        self.assertEqual(F.settle(root,now=self.client.now),1)
        payload=F.R.read_journal(root/'journal')[-1]['Payload']
        self.assertEqual(payload['status'],'PendingReview')
        self.assertTrue(any(i['reason']=='KnownInputRevision' for i in payload['incidents']))

    def test_known_series_archive_tampering_is_rejected(self):
        a=self.collect('a')
        state=a/'known-series.json'
        state.write_text('{}')
        with self.assertRaises(F.FeedError):
            F.verify(a)

    def test_collection_cannot_reuse_observations_from_a_later_capture(self):
        a=self.collect('a')
        self.client.now-=timedelta(minutes=1)
        with self.assertRaises(F.FeedError):
            self.collect('backwards',a)


if __name__ == '__main__':
    unittest.main()
