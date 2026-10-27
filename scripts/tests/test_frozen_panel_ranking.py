import importlib.util
import json
from pathlib import Path
import unittest

import numpy as np

spec = importlib.util.spec_from_file_location('ranking', Path(__file__).resolve().parents[1] / 'compare-frozen-panel-ranking.py')
ranking = importlib.util.module_from_spec(spec)
spec.loader.exec_module(ranking)


class FrozenPanelRankingTests(unittest.TestCase):
    def test_label_maturity_equal_to_cutoff_is_not_trainable(self):
        rows = [{'date': '2023-12-01', 'maturityDate': d} for d in ['2023-12-31', '2024-01-01', '2024-01-02']]
        self.assertEqual(ranking.mature_rows(rows, '2024-01-01'), rows[:1])

    def test_each_training_date_has_equal_total_weight(self):
        rows = [{'date': d} for d in ['A', 'A', 'B', 'B', 'B', 'B']]
        weights = ranking.date_weights(rows)
        self.assertAlmostEqual(sum(weights[:2]), sum(weights[2:]))

    def test_ridge_matches_analytic_penalized_solution(self):
        model = ranking.fit_ridge(np.array([[-1.], [1.]]), np.array([-2., 2.]), np.ones(2), 1.)
        self.assertAlmostEqual(model['coefficients'][0], 1.)
        self.assertAlmostEqual(model['intercept'], 0.)

    def test_prediction_does_not_relearn_fit_scaling(self):
        model = ranking.fit_ridge(np.array([[0.], [2.]]), np.array([0., 2.]), np.ones(2), .01)
        before = json.dumps(model, sort_keys=True)
        ranking.predict_ridge(model, np.array([[1000000.]]))
        self.assertEqual(json.dumps(model, sort_keys=True), before)

    def test_technical_ridge_is_independent_of_fundamental_columns(self):
        rng = np.random.default_rng(7)
        x = rng.normal(size=(40, 8))
        y = rng.normal(size=40)
        a = ranking.fit_models(x, y, np.ones(40), .01)
        x[:, :4] *= 100
        b = ranking.fit_models(x, y, np.ones(40), .01)
        self.assertEqual(a['RidgeTechnical'], b['RidgeTechnical'])

    def test_price_features_cannot_use_future_prices_or_dividends(self):
        close = np.linspace(100, 140, 300)
        dividends = np.zeros(300)
        a = ranking.technical_features(close, dividends, 260)
        close[261:] *= 5
        dividends[261:] = 10
        self.assertEqual(a, ranking.technical_features(close, dividends, 260))

    def test_cash_momentum_excludes_the_last_twenty_one_sessions(self):
        close = np.ones(280) * 100
        close[240:] = 200
        features = ranking.technical_features(close, np.zeros(280), 260)
        self.assertAlmostEqual(features[-1], 0.)
        self.assertAlmostEqual(features[1], 1.)

    def test_weighted_midrank_matches_expanded_tied_observations(self):
        actual = ranking.weighted_ranks(np.array([10., 20., 20., 30.]), np.array([2, 0, 1, 3]))
        np.testing.assert_allclose(actual, [.5, 2., 2., 4.])

    def test_constant_scores_have_undefined_ic(self):
        self.assertIsNone(ranking.spearman(np.ones(5), np.arange(5)))

    def test_circular_blocks_preserve_successive_calendar_months(self):
        sampled = ranking.block_indices(np.random.default_rng(7), 30, 6)
        for start in range(0, 30, 6):
            self.assertTrue(np.all(np.diff(sampled[start:start + 6]) % 30 == 1))

    def test_precision_and_both_block_lengths_are_required(self):
        config = {'minimumLowerIcGainExclusive': .02, 'maximumIntervalWidth': .30,
                  'positiveHalfYears': 4, 'requiredHalfYears': 5}
        intervals = {'3': [.03, .20], '6': [.04, .24]}
        self.assertTrue(ranking.claim_passes(intervals, 4, 5, config))
        self.assertFalse(ranking.claim_passes({'3': [.03, .20], '6': [-.01, .24]}, 4, 5, config))
        self.assertFalse(ranking.claim_passes({'3': [.03, .50], '6': [.04, .24]}, 4, 5, config))
        self.assertFalse(ranking.claim_passes(intervals, 3, 5, config))

    def test_protocol_feature_groups_cannot_be_changed_after_registration(self):
        with self.assertRaises(ValueError):
            ranking.validate_models({'RidgeTechnical': ['RevenueYoY']})

    def test_relative_labels_must_use_the_exact_frozen_panel_mean(self):
        rows = [{'date': '2024-01-31', 'grossCashReturn': .1, 'target': -.1},
                {'date': '2024-01-31', 'grossCashReturn': .3, 'target': .1}]
        ranking.validate_panel_targets(rows)
        rows[0]['target'] = 0
        with self.assertRaises(ValueError):
            ranking.validate_panel_targets(rows)

    def test_issuer_bootstrap_rejects_undefined_correlation_draws(self):
        rows = [{'date': '2024-01-31', 'symbol': s, 'target': float(i), 'Momentum': float(i),
                 'RidgeTechnical': float(1 - i), 'RidgeCombined': float(1 - i)}
                for i, s in enumerate(['A', 'B'])]
        cfg = {'replicates': 20, 'seed': 7, 'calendarStart': '2024-01', 'calendarEndInclusive': '2024-01',
               'maximumAttempts': 1000, 'twoSidedIntervalLevel': .975}
        intervals, diagnostics, draws = ranking.bootstrap(rows, cfg, ['A', 'B'], 3)
        self.assertEqual(len(draws), 20)
        self.assertGreater(diagnostics['rejected'], 0)
        np.testing.assert_allclose(intervals, [[-2, -2], [0, 0]])


if __name__ == '__main__':
    unittest.main()
