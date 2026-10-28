import copy
import importlib.util
import sys
import unittest
from datetime import timedelta
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).parent))
import test_ranking_prospective as legacy_fixtures

SPEC = importlib.util.spec_from_file_location('ranking_v2', ROOT/'scripts/ranking-prospective-v2.py')
M = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(M)


class RankingSettlementV2Tests(unittest.TestCase):
    def setUp(self):
        self.fixture = legacy_fixtures.RankingProspectiveTests()
        self.fixture.setUp()
        self.addCleanup(self.fixture.doCleanups)
        f = self.fixture
        self.run = f.root/'v2-run'
        self.policy = ROOT/'research/prospective-ranking/policy.v2.json'
        M.register(self.policy, ROOT/'research/new-panel-ranking/results/2026-models.json', f.cal, self.run,
                   'a'*40, now=f.decision-timedelta(days=1))
        p,r,now = f.snapshot()
        M.record_forecast(self.run, f.calendar[f.i]['session'], p,r,now=now)
        self.original_forecast = copy.deepcopy(M.read_journal(self.run)[0])

    def settle(self, change=None, days=0):
        f=self.fixture
        p,r,now=f.snapshot(f.i+63, change)
        return M.record_outcomes(self.run,p,r,now=now+timedelta(days=days))

    def test_missing_member_is_pending_then_recovery_completes_once_without_rewriting(self):
        self.assertEqual(self.settle(lambda s:s.pop('ORCL')),1)
        events=M.read_journal(self.run)
        self.assertEqual(events[-1]['Kind'],'RankingSettlementAttempt')
        self.assertEqual(events[-1]['Payload']['status'],'PendingData')
        self.assertEqual(len(events[-1]['Payload']['members']),19)
        self.assertEqual(M.report(self.run)['pendingDataCohorts'],1)
        self.assertEqual(self.settle(),1)
        self.assertEqual(self.settle(),0)
        events=M.read_journal(self.run)
        self.assertEqual(events[0],self.original_forecast)
        self.assertEqual(events[-1]['Payload']['status'],'Complete')
        self.assertEqual(len(events[-1]['Payload']['members']),19)
        self.assertEqual(M.report(self.run)['completeCohorts'],1)
        self.assertEqual(M.report(self.run)['pendingDataCohorts'],0)
        self.assertEqual(M.report(self.run)['settlementAttempts'],1)

    def test_identical_retry_is_idempotent_but_deadline_still_finalizes(self):
        missing=lambda s:s.pop('ORCL')
        self.assertEqual(self.settle(missing),1)
        before=M.file_hash(self.run/'events.jsonl')
        self.assertEqual(self.settle(missing),0)
        self.assertEqual(M.file_hash(self.run/'events.jsonl'),before)
        self.assertEqual(self.settle(missing,days=11),1)
        self.assertEqual(M.read_journal(self.run)[-1]['Payload']['status'],'Unresolved')
        self.assertEqual(self.settle(days=12),0)
        self.assertEqual(M.report(self.run)['unresolvedCohorts'],1)

    def test_missing_exit_session_is_pending_until_a_complete_capture_arrives(self):
        self.assertEqual(self.settle(lambda s:s['ORCL'].pop()),1)
        self.assertEqual(M.read_journal(self.run)[-1]['Payload']['incidents'][0]['reason'],'MissingOutcomeSession')
        self.assertEqual(self.settle(),1)
        self.assertEqual(M.read_journal(self.run)[-1]['Payload']['status'],'Complete')

    def test_actual_known_revision_remains_a_review_incident(self):
        revision=lambda s:s['ORCL'][0].update(close=100.5)
        self.assertEqual(self.settle(revision),1)
        self.assertEqual(M.read_journal(self.run)[-1]['Payload']['status'],'PendingReview')
        self.assertEqual(M.read_journal(self.run)[-1]['Payload']['incidents'][0]['reason'],'KnownInputRevision')
        self.assertEqual(M.report(self.run)['pendingReviewCohorts'],1)
        self.assertEqual(self.settle(revision,days=11),1)
        self.assertEqual(M.report(self.run)['unresolvedCohorts'],1)

    def test_unsupported_action_never_silently_enters_complete_metrics(self):
        self.assertEqual(self.settle(lambda s:s['ORCL'][self.fixture.i+2].update(action='Merger')),1)
        self.assertEqual(M.report(self.run)['pendingReviewCohorts'],1)
        self.assertEqual(M.report(self.run)['metrics'],[])
        self.assertFalse(M.report(self.run)['predictiveGatePassed'])

    def test_no_attempt_is_issued_before_maturity(self):
        f=self.fixture
        p,r,now=f.snapshot(f.i+62)
        self.assertEqual(M.record_outcomes(self.run,p,r,now=now),0)
        self.assertEqual(len(M.read_journal(self.run)),1)

    def test_late_first_observation_cannot_complete_after_deadline(self):
        f=self.fixture
        p,r,now=f.snapshot(f.i+63)
        late=now+timedelta(days=11)
        snapshot=M.load(p)
        snapshot['capturedAt']=late.isoformat()
        for b in snapshot['series']['ORCL'][f.i+1:]:
            b['availableAt']=late.isoformat()
        f.write(p,snapshot)
        receipt=M.load(r);receipt['snapshotSha256']=M.file_hash(p);f.write(r,receipt)
        self.assertEqual(M.record_outcomes(self.run,p,r,now=late),1)
        self.assertEqual(M.read_journal(self.run)[-1]['Payload']['status'],'Unresolved')
        self.assertEqual(M.read_journal(self.run)[-1]['Payload']['incidents'][0]['reason'],'OutcomeAfterDeadline')

    def test_v1_is_readable_by_unchanged_legacy_reader_and_rejected_by_v2(self):
        self.assertEqual(legacy_fixtures.M.read_journal(self.fixture.run), [])
        with self.assertRaises(ValueError):
            M.read_journal(self.fixture.run)

    def test_invalid_grace_policy_fails_before_creating_registration(self):
        policy=M.load(self.policy);policy['settlement']['dataGraceCalendarDays']=0
        invalid=self.fixture.root/'invalid-policy.json';self.fixture.write(invalid,policy)
        with self.assertRaises(ValueError):
            M.register(invalid,ROOT/'research/new-panel-ranking/results/2026-models.json',self.fixture.cal,
                       self.fixture.root/'invalid','a'*40,now=self.fixture.decision-timedelta(days=1))


if __name__=='__main__':
    unittest.main()
