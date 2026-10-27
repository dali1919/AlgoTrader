import importlib.util
from pathlib import Path
import unittest
import numpy as np

SCRIPT = Path(__file__).resolve().parents[1] / 'ablate-relative-fundamental.py'
spec = importlib.util.spec_from_file_location('ablation', SCRIPT)
study = importlib.util.module_from_spec(spec)
spec.loader.exec_module(study)


class FundamentalAblationTests(unittest.TestCase):
    def test_feature_groups_are_disjoint_and_recombine_original_order(self):
        self.assertEqual(study.FEATURE_GROUPS['RidgeFundamental'], (0, 1, 2, 3))
        self.assertEqual(study.FEATURE_GROUPS['RidgeTechnical'], (4, 5, 6, 7))
        self.assertEqual(study.FEATURE_GROUPS['RidgeCombined'], tuple(range(8)))

    def test_technical_fit_cannot_use_fundamental_columns(self):
        x = np.arange(80, dtype=float).reshape(10, 8)
        y = np.sin(np.arange(10))
        before = study.fit_variants(x, y, np.ones(10), .01)
        x[:, :4] = np.arange(40).reshape(10, 4) ** 2
        after = study.fit_variants(x, y, np.ones(10), .01)
        self.assertEqual(before['RidgeTechnical'], after['RidgeTechnical'])
        self.assertNotEqual(before['RidgeFundamental'], after['RidgeFundamental'])

    def test_fundamental_fit_cannot_use_technical_columns(self):
        x = np.arange(80, dtype=float).reshape(10, 8)
        y = np.cos(np.arange(10))
        before = study.fit_variants(x, y, np.ones(10), .01)
        x[:, 4:] = -3 * x[:, 4:] ** 2
        after = study.fit_variants(x, y, np.ones(10), .01)
        self.assertEqual(before['RidgeFundamental'], after['RidgeFundamental'])

    def test_equal_maturity_is_excluded_from_all_three_fits(self):
        rows = [{'date': '2023-01-01', 'exitSession': '2024-01-01'},
                {'date': '2023-01-02', 'exitSession': '2023-12-29'}]
        self.assertEqual(study.common.mature_rows(rows, '2024-01-01'), [rows[1]])

    def test_reloaded_variant_predictions_use_declared_columns(self):
        x = np.arange(80, dtype=float).reshape(10, 8)
        fits = study.fit_variants(x, np.sin(np.arange(10)), np.ones(10), .01)
        scores = study.predict_variants(fits, x)
        changed = x.copy(); changed[:, :4] += 1000
        other = study.predict_variants(fits, changed)
        np.testing.assert_array_equal(scores['RidgeTechnical'], other['RidgeTechnical'])
        self.assertGreater(np.max(np.abs(scores['RidgeFundamental'] - other['RidgeFundamental'])), 1)

    def test_gate_requires_both_claims_and_five_half_years(self):
        cfg = {'positiveHalfYears': 4, 'requiredHalfYears': 5, 'minimumLowerBoundExclusive': 0}
        claims = [{'interval': [.01, .2], 'positiveFolds': 4}] * 2
        self.assertTrue(study.passes_gate(claims, 5, 0, cfg, .05))
        self.assertFalse(study.passes_gate(claims[:1], 5, 0, cfg, .05))
        self.assertFalse(study.passes_gate(claims, 4, 0, cfg, .05))
        self.assertFalse(study.passes_gate(claims, 5, .06, cfg, .05))
        self.assertFalse(study.passes_gate([claims[0], {'interval': [0, .2], 'positiveFolds': 5}], 5, 0, cfg, .05))

    def test_calendar_retains_missing_months(self):
        calendar = study.month_calendar('2024-01', '2026-06')
        self.assertEqual(len(calendar), 30)
        self.assertEqual(calendar[19:21], ['2025-08', '2025-09'])

    def test_constant_predictions_fail_without_dropping_date(self):
        panel = [{'date': '2024-01-31', 'symbol': str(i), 'fold': '2024H1', 'sector': 'S',
                  'target': float(i), 'grossReturn': float(i),
                  **{m: 1. for m in study.MODELS}} for i in range(4)]
        with self.assertRaisesRegex(ValueError, 'Undefined'):
            study.monthly_metrics(panel)

    def test_issuer_duplicate_ranks_match_explicit_replication(self):
        self.assertAlmostEqual(study.common.spearman([1, 3, 2], [2, 1, 3], [2, 0, 1]),
                               study.common.spearman([1, 1, 2], [2, 2, 3]))

    def test_weights_total_one_per_date_across_all_variants(self):
        rows = [{'date': 'a'}, {'date': 'a'}, {'date': 'b'}]
        np.testing.assert_allclose(study.common.date_weights(rows), [.5, .5, 1.])

    def test_bootstrap_is_reproducible_with_calendar_gap(self):
        protocol = {'uncertainty': {'calendarStart': '2024-01', 'calendarEndInclusive': '2024-03',
                                   'seed': 19, 'replicates': 20, 'maximumAttempts': 1000,
                                   'calendarBlockMonths': 3, 'twoSidedIntervalLevel': .975}}
        rows = [{'date': day, 'symbol': str(i), 'target': float(i),
                 'RidgeTechnical': float((i + 2) % 10), 'RidgeFundamental': float(9 - i),
                 'RidgeCombined': float(i)} for day in ('2024-01-31', '2024-03-28') for i in range(10)]
        first, support = study.bootstrap(rows, protocol, list(map(str, range(10))))
        second, other = study.bootstrap(rows, protocol, list(map(str, range(10))))
        np.testing.assert_array_equal(first, second)
        self.assertEqual(support, other)
        self.assertEqual(support['accepted'], 20)
        self.assertGreater(first[1, 0], 0)

    def test_undefined_bootstrap_draws_cannot_create_a_passing_interval(self):
        protocol = {'uncertainty': {'calendarStart': '2024-01', 'calendarEndInclusive': '2024-01',
                                   'seed': 19, 'replicates': 2, 'maximumAttempts': 3,
                                   'calendarBlockMonths': 3, 'twoSidedIntervalLevel': .975}}
        rows = [{'date': '2024-01-31', 'symbol': str(i), 'target': float(i),
                 **{m: 1. for m in study.MODELS}} for i in range(3)]
        with self.assertRaisesRegex(ValueError, 'Insufficient'):
            study.bootstrap(rows, protocol, ['0', '1', '2'])


if __name__ == '__main__':
    unittest.main()
