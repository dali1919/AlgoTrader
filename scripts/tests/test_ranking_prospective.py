import copy
import importlib.util
import json
import tempfile
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location('ranking_prospective', ROOT / 'scripts/ranking-prospective.py')
M = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(M)


class RankingProspectiveTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.policy = json.loads((ROOT / 'research/prospective-ranking/policy.v1.json').read_text())
        self.calendar = []
        day = datetime(2025, 1, 1, tzinfo=timezone.utc)
        while len(self.calendar) < 600:
            if day.weekday() < 5:
                self.calendar.append({'session': day.date().isoformat(),
                                      'openAt': day.replace(hour=14).isoformat(),
                                      'closeAt': day.replace(hour=21).isoformat()})
            day += timedelta(days=1)
        self.i = next(i for i, s in enumerate(self.calendar) if s['session'] == '2026-02-27')
        self.decision = M.utc(self.calendar[self.i]['closeAt']) + timedelta(hours=1)
        self.cal = self.root / 'calendar.json'
        self.write(self.cal, {'sessions': self.calendar, 'evidence': 'Synthetic weekday fixture, not exchange evidence'})
        self.policy_path = self.root / 'policy.json'
        self.write(self.policy_path, self.policy)
        self.run = self.root / 'run'
        M.register(self.policy_path, ROOT / 'research/new-panel-ranking/results/2026-models.json',
                   self.cal, self.run, 'a' * 40, now=self.decision - timedelta(days=1))

    def write(self, path, value):
        path.write_text(json.dumps(value), encoding='utf-8')

    def snapshot(self, end=None, change=None):
        end = self.i if end is None else end
        bars = [{'session': s['session'], 'availableAt': s['closeAt'], 'open': 100., 'high': 102.,
                 'low': 98., 'close': 100., 'cash': 0., 'split': 1., 'action': 'None'}
                for s in self.calendar[:end + 1]]
        series = {r['symbol']: copy.deepcopy(bars) for r in self.policy['issuers']}
        if change:
            change(series)
        path = self.root / 'snapshot.json'
        captured = M.utc(self.calendar[end]['closeAt']) + timedelta(seconds=1)
        self.write(path, {'currency': 'USD', 'priceConvention': 'RawUnadjusted',
                         'capturedAt': captured.isoformat(), 'series': series})
        receipt = self.root / 'receipt.json'
        self.write(receipt, {'snapshotSha256': M.file_hash(path), 'calendarSha256': M.file_hash(self.cal),
                            'status': 'ReviewedNormalizedCapture', 'evidence': 'Synthetic fixture only'})
        return path, receipt, max(captured, self.decision + timedelta(seconds=1))

    def forecast(self):
        p, r, now = self.snapshot()
        return M.record_forecast(self.run, self.calendar[self.i]['session'], p, r, now=now)

    def test_scores_are_generated_from_bound_model_and_all_panel_members_are_retained(self):
        event = self.forecast()
        self.assertEqual(len(event['Payload']['members']), 19)
        self.assertEqual(len(event['Payload']['audit']), 19)
        self.assertEqual(event['Payload']['status'], 'ForecastRecorded')
        self.assertAlmostEqual(event['Payload']['members'][0]['Momentum'], 0.)
        model = M.load(self.run / 'modelset.json')['models']['RidgeTechnical']
        expected = model['intercept'] + sum(-a / b * c for a, b, c in zip(model['mean'], model['scale'], model['coefficients']))
        self.assertAlmostEqual(event['Payload']['members'][0]['RidgeTechnical'], expected)

    def test_backdated_future_nonmonthly_duplicate_and_after_entry_forecasts_are_rejected(self):
        p, r, now = self.snapshot()
        session = self.calendar[self.i]['session']
        for at, date in [(self.decision - timedelta(seconds=1), session),
                         (M.utc(self.calendar[self.i+1]['openAt']), session),
                         (now, self.calendar[self.i-1]['session'])]:
            with self.subTest(at=at, date=date), self.assertRaises(ValueError):
                M.record_forecast(self.run, date, p, r, now=at)
        M.record_forecast(self.run, session, p, r, now=now)
        with self.assertRaises(ValueError):
            M.record_forecast(self.run, session, p, r, now=now)

    def test_complete_mature_labels_are_centered_on_original_panel_and_idempotent(self):
        self.forecast()
        p, r, now = self.snapshot(self.i+62)
        self.assertEqual(M.record_outcomes(self.run, p, r, now=now), 0)
        p, r, now = self.snapshot(self.i+63, lambda s: s['ORCL'][-1].update(close=101.))
        self.assertEqual(M.record_outcomes(self.run, p, r, now=now), 1)
        self.assertEqual(M.record_outcomes(self.run, p, r, now=now), 0)
        outcome = M.read_journal(self.run)[-1]['Payload']
        self.assertEqual(outcome['status'], 'Complete')
        self.assertEqual(len(outcome['members']), 19)
        self.assertAlmostEqual(sum(m['relativeReturn'] for m in outcome['members']), 0.)
        self.assertAlmostEqual(outcome['members'][0]['grossReturn'], .01)

    def test_unsupported_future_action_is_visible_and_never_drops_a_member(self):
        self.forecast()
        p, r, now = self.snapshot(self.i+63, lambda s: s['ORCL'][self.i+2].update(action='Merger'))
        M.record_outcomes(self.run, p, r, now=now)
        result = M.read_journal(self.run)[-1]['Payload']
        self.assertEqual(result['status'], 'Unresolved')
        self.assertEqual(len(result['members']), 19)
        self.assertIsNone(result['benchmarkReturn'])
        self.assertTrue(any(x['symbol'] == 'ORCL' and x['reason'] == 'UnsupportedAction' for x in result['incidents']))
        self.assertFalse(M.report(self.run)['predictiveGatePassed'])
        self.assertEqual(M.report(self.run)['unresolvedCohorts'], 1)

    def test_missing_mature_member_is_an_incident_not_an_exclusion(self):
        self.forecast()
        p, r, now = self.snapshot(self.i+63, lambda s: s.pop('ORCL'))
        M.record_outcomes(self.run, p, r, now=now)
        self.assertEqual(M.read_journal(self.run)[-1]['Payload']['status'], 'Unresolved')

    def test_verified_split_and_dividends_follow_share_wealth_arithmetic(self):
        bars = [{'open': 100., 'close': 100., 'cash': 9., 'split': 1., 'action': 'None'},
                {'open': 50., 'close': 50., 'cash': 0., 'split': 2., 'action': 'Split', 'actionVerified': True},
                {'open': 50., 'close': 50., 'cash': 1., 'split': 1., 'action': 'None'}]
        self.assertAlmostEqual(M.cash_return(bars), .02)
        self.assertEqual(M.features([{'close': 100., 'cash': 0., 'split': 1., 'action': 'None'}] * 252 +
                                    [{'close': 50., 'cash': 0., 'split': 2., 'action': 'Split', 'actionVerified': True}])[0], 0.)
        bars[-1].update(split=2., action='Split')
        with self.assertRaises(ValueError):
            M.cash_return(bars)

    def test_revised_known_prefix_blocks_outcomes_without_changing_forecasts(self):
        self.forecast()
        p, r, now = self.snapshot(self.i+63, lambda s: s['ORCL'][0].update(close=100.5))
        M.record_outcomes(self.run, p, r, now=now)
        result = M.read_journal(self.run)[-1]['Payload']
        self.assertEqual(result['status'], 'Unresolved')
        self.assertTrue(any(x['reason'] == 'KnownInputRevision' for x in result['incidents']))

    def test_tampering_future_input_and_invalid_receipt_fail_before_forecast(self):
        p, r, now = self.snapshot(self.i+1)
        with self.assertRaises(ValueError):
            M.record_forecast(self.run, self.calendar[self.i]['session'], p, r, now=self.decision+timedelta(seconds=1))
        p, r, now = self.snapshot()
        self.write(r, {})
        with self.assertRaises(ValueError):
            M.record_forecast(self.run, self.calendar[self.i]['session'], p, r, now=now)
        self.assertEqual(M.read_journal(self.run), [])

    def test_blocked_panel_records_audit_without_issuing_predictions(self):
        p, r, now = self.snapshot(change=lambda s: [s.pop(k) for k in list(s)[:5]])
        result = M.record_forecast(self.run, self.calendar[self.i]['session'], p, r, now=now)['Payload']
        self.assertEqual(result['status'], 'BlockedSupport')
        self.assertEqual(len(result['audit']), 19)
        self.assertEqual(result['members'], [])

    def test_archive_lock_chain_and_restart_integrity(self):
        self.forecast()
        with M.journal_lock(self.run), self.assertRaises(FileExistsError):
            self.forecast()
        self.assertEqual(len(M.read_journal(self.run)), 1)
        event = M.read_journal(self.run)[0]
        archive = self.run / 'captures' / event['Payload']['snapshotSha256']
        archive.write_text('{}')
        with self.assertRaises(ValueError):
            M.read_journal(self.run)

    def test_registration_rejects_trading_refit_and_changed_model_shapes(self):
        for field, value in [('automaticTrading', True), ('horizonSessions', 5), ('minimumNames', 1)]:
            policy = copy.deepcopy(self.policy)
            policy[field] = value
            self.write(self.policy_path, policy)
            with self.subTest(field=field), self.assertRaises(ValueError):
                M.register(self.policy_path, ROOT / 'research/new-panel-ranking/results/2026-models.json',
                           self.cal, self.root / 'other', 'a'*40, now=self.decision-timedelta(days=1))

    def test_changed_model_and_calendar_are_rejected_on_restart(self):
        model_path = self.run / 'modelset.json'
        model = M.load(model_path)
        original = model_path.read_bytes()
        model['models']['RidgeTechnical']['coefficients'][0] += 1
        self.write(model_path, model)
        with self.assertRaises(ValueError):
            M.read_journal(self.run)
        model_path.write_bytes(original)
        self.write(self.run / 'calendar.json', {'sessions': []})
        with self.assertRaises(ValueError):
            M.read_journal(self.run)

    def test_event_chain_edits_are_rejected(self):
        self.forecast()
        journal = self.run / 'events.jsonl'
        event = json.loads(journal.read_text())
        event['Payload']['members'][0]['Momentum'] = 9
        journal.write_text(json.dumps(event)+'\n')
        with self.assertRaises(ValueError):
            M.read_journal(self.run)

    def test_unverified_split_is_not_treated_as_a_normal_return(self):
        self.forecast()
        p, r, now = self.snapshot(self.i+63, lambda s: s['ORCL'][self.i+2].update(split=2., action='Split'))
        M.record_outcomes(self.run, p, r, now=now)
        self.assertEqual(M.report(self.run)['unresolvedCohorts'], 1)
        self.assertEqual(M.report(self.run)['completeCohorts'], 0)

    def test_entry_day_dividend_is_excluded_but_later_cash_is_reinvested(self):
        bars = [{'open': 100., 'close': 100., 'cash': 10., 'split': 1., 'action': 'None'},
                {'open': 100., 'close': 100., 'cash': 2., 'split': 1., 'action': 'None'}]
        self.assertAlmostEqual(M.cash_return(bars), .02)
        self.assertAlmostEqual(M.cash_return(bars[:1]), 0.)

    def test_capture_after_cutoff_or_invalid_prices_do_not_issue_a_forecast(self):
        p, r, now = self.snapshot()
        snapshot = M.load(p)
        snapshot['capturedAt'] = (self.decision+timedelta(seconds=1)).isoformat()
        self.write(p, snapshot)
        receipt = M.load(r)
        receipt['snapshotSha256'] = M.file_hash(p)
        self.write(r, receipt)
        with self.assertRaises(ValueError):
            M.record_forecast(self.run, self.calendar[self.i]['session'], p, r, now=now)
        p, r, now = self.snapshot(change=lambda s: s['ORCL'][-1].update(low=101.))
        with self.assertRaises(ValueError):
            M.record_forecast(self.run, self.calendar[self.i]['session'], p, r, now=now)
        self.assertEqual(M.read_journal(self.run), [])

    def test_undefined_rank_is_reported_as_undefined_without_fake_zero(self):
        self.assertIsNone(M.rank_ic([1, 1, 1], [1, 2, 3]))
        self.assertAlmostEqual(M.rank_ic([1, 2, 2, 4], [1, 2, 2, 4]), 1.)


if __name__ == '__main__':
    unittest.main()
