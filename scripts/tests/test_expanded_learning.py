import importlib.util
from pathlib import Path
import unittest

spec = importlib.util.spec_from_file_location('expanded', Path(__file__).resolve().parents[1] / 'collect-expanded-learning.py')
expanded = importlib.util.module_from_spec(spec)
spec.loader.exec_module(expanded)


class ExpandedLearningTests(unittest.TestCase):
    def plan(self):
        return dict(observationStart='2006-01-01', priceStart='2004-10-01', priceEndExclusive='2026-10-17',
                    evaluationCutoff='2026-10-16T23:59:59+00:00',
                    issuers=[dict(symbol='AAPL', cik='0000320193', sector='Technology', cohort='Development'),
                             dict(symbol='IBM', cik='0000051143', sector='Technology', cohort='External')])

    def test_declared_learning_symbols_must_match_registered_roles(self):
        p = self.plan(); p['developmentSymbols'] = ['IBM']
        with self.assertRaises(ValueError): expanded.validate_plan(p)

    def test_fresh_holdout_cannot_contain_a_learning_issuer(self):
        p = self.plan(); p['freshExternalSymbols'] = ['AAPL']
        with self.assertRaises(ValueError): expanded.validate_plan(p)

    def test_cohort_overlap_is_rejected(self):
        p = self.plan(); p['issuers'].append(dict(p['issuers'][0], cohort='External'))
        with self.assertRaises(ValueError): expanded.validate_plan(p)

    def test_warmup_must_precede_requested_observations(self):
        p = self.plan(); p['priceStart'] = '2006-01-01'
        with self.assertRaises(ValueError): expanded.validate_plan(p)

    def test_registered_dates_and_disjoint_cohorts_are_accepted(self):
        expanded.validate_plan(self.plan())

    def test_shortened_reused_history_fails_coverage(self):
        series = dict(Symbol='AAPL', Bars=[dict(Session='2016-01-04'), dict(Session='2026-10-16')])
        with self.assertRaises(ValueError): expanded.qualify_history(series, self.plan(), listed_at='1980-12-12')

    def test_late_listing_is_disclosed_instead_of_backfilled(self):
        p = self.plan(); series = dict(Symbol='ABBV', Bars=[dict(Session='2013-01-02'), dict(Session='2026-10-16')])
        result = expanded.qualify_history(series, p, listed_at='2013-01-02')
        self.assertEqual(result['status'], 'LaterListing')
        self.assertEqual(result['requestedObservationStart'], '2006-01-01')


if __name__ == '__main__': unittest.main()
