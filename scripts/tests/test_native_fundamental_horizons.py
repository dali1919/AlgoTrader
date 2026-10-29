import importlib.util
import unittest
from datetime import timedelta
from pathlib import Path

SPEC = importlib.util.spec_from_file_location('fundamental_fixture', Path(__file__).with_name('test_native_fundamental.py'))
FIXTURE = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(FIXTURE)
MODULE = FIXTURE.MODULE


class HorizonAuditTests(unittest.TestCase):
    def rows(self, count, horizon, sessions):
        rows, baseline = FIXTURE.CorporateAuditTests().rows(count)
        for observed, original in zip(rows, baseline):
            end = MODULE.METRICS.timestamp(observed['asOf']) + timedelta(days=sessions)
            observed['labelEndAt'] = original['labelEndAt'] = end.isoformat()
            original['horizon'] = horizon
            original['horizonSessions'] = sessions
        return rows, baseline

    def test_medium_uses63date_blocks_and_four_comparison_adjustment(self):
        rows, baseline = self.rows(394, 'Medium', 63)
        result = MODULE.analyze(rows, baseline, horizon='Medium')
        for comparison in result['primaryComparisons'].values():
            self.assertEqual(comparison['interval']['blockSessions'], 63)
            self.assertEqual(comparison['interval']['perComparisonAlpha'], .0125)
        self.assertEqual(result['horizon'], 'Medium')

    def test_long205dates_cannot_issue_interval_or_pass_even_with_perfect_gain(self):
        rows, baseline = self.rows(205, 'Long', 252)
        result = MODULE.analyze(rows, baseline, horizon='Long')
        self.assertEqual(result['status'], 'InsufficientIndependentHistory')
        for comparison in result['primaryComparisons'].values():
            self.assertEqual(comparison['interval']['blockSessions'], 252)
            self.assertNotIn('lower', comparison['interval'])

    def test_using_a_short_baseline_for_medium_is_refused(self):
        rows, baseline = self.rows(80, 'Short', 5)
        with self.assertRaises(MODULE.AuditError):
            MODULE.analyze(rows, baseline, horizon='Medium')

    def test_cross_horizon_verification_is_refused(self):
        rows, baseline = self.rows(394, 'Medium', 63)
        report = MODULE.analyze(rows, baseline, horizon='Medium')
        native = dict(status='Verified', horizon='Long', horizonSessions=252, targetId='long',
                      verifiedObservationsPerVariant=len(rows), maximumProbabilityError=0,
                      metrics={name[0].upper()+name[1:]: report['metrics'][name] for name in ['technical','technicalAvailability','corporate','combined']})
        with self.assertRaises(MODULE.AuditError): MODULE.verify_replay(report, native)
